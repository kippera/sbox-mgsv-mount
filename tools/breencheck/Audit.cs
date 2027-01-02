using System.Reflection;
using Breen;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

/// Lists every host type and member the scripts use (by Roslyn's binding against the same assemblies) and asks the
/// engine's script resolver whether scripts may use it: the members Breen would refuse at run time.
static class Audit
{
  public static int Run(string assets, string managed, string[] extra, List<Assembly> loaded, IResolver engine)
  {
    var refs = new List<MetadataReference>();
    var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
    foreach (var f in Directory.GetFiles(runtimeDir, "*.dll")) { try { AssemblyName.GetAssemblyName(f); refs.Add(MetadataReference.CreateFromFile(f)); } catch { } }
    foreach (var f in Directory.GetFiles(managed, "Sandbox.*.dll").Concat(extra)) { try { AssemblyName.GetAssemblyName(f); refs.Add(MetadataReference.CreateFromFile(f)); } catch { } }
    var usings = "global using Sandbox; global using System; global using System.Collections.Generic; global using System.Linq; global using System.Threading.Tasks; global using static Sandbox.Internal.GlobalGameNamespace;";
    var trees = new List<SyntaxTree> { CSharpSyntaxTree.ParseText(usings, new CSharpParseOptions(LanguageVersion.Preview), path: "usings.cs") };
    var files = Directory.GetFiles(assets, "*.csx", SearchOption.AllDirectories).OrderBy(f => f).ToList();
    foreach (var f in files) trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(f), new CSharpParseOptions(LanguageVersion.Preview), path: Path.GetFileName(f)));
    var comp = CSharpCompilation.Create("audit", trees, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Disable));
    int compileErrors = 0;
    foreach (var d in comp.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)) { Console.WriteLine("roslyn: " + d); compileErrors++; }

    var typeCache = new Dictionary<string, Type>();
    Type Reflect(ITypeSymbol t)
    {
      if (t is not INamedTypeSymbol n) return null;
      var def = n.OriginalDefinition;
      string name = def.ContainingType != null ? Meta(def) : (def.ContainingNamespace.IsGlobalNamespace ? "" : def.ContainingNamespace.ToDisplayString() + ".") + def.MetadataName;
      if (typeCache.TryGetValue(name, out var c)) return c;
      Type found = null;
      foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) { try { found = a.GetType(name); } catch { } if (found != null) break; }
      return typeCache[name] = found;
    }
    string Meta(INamedTypeSymbol t) => t.ContainingType != null ? Meta(t.ContainingType) + "+" + t.MetadataName : (t.ContainingNamespace.IsGlobalNamespace ? "" : t.ContainingNamespace.ToDisplayString() + ".") + t.MetadataName;

    var memberCache = new Dictionary<Type, HashSet<string>>();
    HashSet<string> Allowed(Type t)
    {
      if (memberCache.TryGetValue(t, out var s)) return s;
      var list = new List<MemberInfo>();
      try { engine.GetMembers(t, list); } catch (Exception e) { Console.WriteLine($"  (GetMembers {t.FullName} threw {e.Message})"); }
      try { if (engine is IScriptTypeResolver str) str.GetBaseMembers(t, list); } catch { }   // protected ones, for overrides and base calls
      return memberCache[t] = list.Select(m => m.Name).ToHashSet();
    }
    bool TypeAllowed(Type t)
    {
      if (t.IsGenericType && !t.IsGenericTypeDefinition) t = t.GetGenericTypeDefinition();
      Type r = null;
      try { r = engine.ResolveType(t.FullName.Replace('+', '.'), ResolveFilter.AnyType); } catch { }
      if (r == null) try { r = engine.ResolveType(t.Name, ResolveFilter.AnyType); } catch { }
      if (r == null) try { r = engine.ResolveTypeFallback(t.FullName.Replace('+', '.'), ResolveFilter.AnyType); } catch { }
      return r != null;
    }

    var problems = new SortedSet<string>();
    var unverified = new SortedSet<string>();
    var seen = new HashSet<string>();
    int checkedCount = 0;
    foreach (var tree in comp.SyntaxTrees.Skip(1))
    {
      var model = comp.GetSemanticModel(tree);
      foreach (var node in tree.GetRoot().DescendantNodes())
      {
        if (node is not (SimpleNameSyntax or MemberAccessExpressionSyntax or ObjectCreationExpressionSyntax or ElementAccessExpressionSyntax or BinaryExpressionSyntax or ForEachStatementSyntax)) continue;
        var symbol = model.GetSymbolInfo(node).Symbol;
        if (node is ForEachStatementSyntax fe) { var info = model.GetForEachStatementInfo(fe); symbol = info.GetEnumeratorMethod; }
        if (symbol == null) continue;
        // var names no type in the script (Breen infers it), so it needs none from the resolver
        if (node is IdentifierNameSyntax { IsVar: true }) continue;
        if (symbol.Locations.Any(l => l.IsInSource)) continue;   // the scripts' own
        var line = tree.GetLineSpan(node.Span).StartLinePosition.Line + 1;
        var where = $"{Path.GetFileName(tree.FilePath)}:{line}";
        switch (symbol)
        {
          case INamedTypeSymbol nt:
          {
            var rt = Reflect(nt); if (rt == null) break;
            var key = "T:" + rt.FullName; if (!seen.Add(key)) break; checkedCount++;
            // The runtime's own types (enums too) Breen knows itself. Any other enum is named through the engine's
            // resolver like a class: a mount's enum it doesn't mark is refused (Breen binds only its members itself)
            if (rt.Assembly.GetName().Name is "System.Private.CoreLib" or "System.Runtime" or "System.Collections" or "System.Linq") break;
            if (!TypeAllowed(rt)) problems.Add($"type {rt.FullName} (first at {where})");
            break;
          }
          case IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol:
          {
            if (symbol is IMethodSymbol ms && ms.MethodKind is MethodKind.BuiltinOperator or MethodKind.LocalFunction or MethodKind.AnonymousFunction) break;
            var name = symbol is IMethodSymbol m2 && m2.MethodKind == MethodKind.Constructor ? ".ctor" : symbol is IPropertySymbol { IsIndexer: true } ? "Item" : symbol.Name;
            if (symbol is IMethodSymbol m3 && m3.ReducedFrom != null) symbol = m3.ReducedFrom;  // extension: on its static class
            // The receiver's type, as the script sees it (members are listed per type, inherited ones included)
            ITypeSymbol receiver = symbol.ContainingType;
            if (node is MemberAccessExpressionSyntax ma && !symbol.IsStatic && !(symbol is IMethodSymbol m4 && m4.IsExtensionMethod))
            { var rtype = model.GetTypeInfo(ma.Expression).Type; if (rtype != null && rtype.TypeKind != TypeKind.TypeParameter) receiver = rtype; }
            var rr = Reflect(receiver); if (rr == null) break;
            if (rr.IsGenericType && !rr.IsGenericTypeDefinition) rr = rr.GetGenericTypeDefinition();
            var key = "M:" + rr.FullName + "." + name; if (!seen.Add(key)) break; checkedCount++;
            if (rr.Namespace != null && rr.Namespace.StartsWith("System") && !rr.FullName.StartsWith("System.Collections") && rr.Assembly.GetName().Name.StartsWith("System") && false) break;
            // The runtime's own types (strings, collections, maths, enums) Breen binds itself: not the engine's to refuse
            if (rr.Assembly.GetName().Name is "System.Private.CoreLib" or "System.Runtime" or "System.Collections" or "System.Linq" or "System.Runtime.Extensions" || rr.IsEnum) { unverified.Add(rr.FullName + "." + name); break; }
            var allowed = Allowed(rr);
            if (!allowed.Contains(name)) problems.Add($"member {rr.FullName}.{name} (first at {where})");
            break;
          }
        }
      }
    }
    Console.WriteLine($"audit: {checkedCount} host types and members checked against the engine's script resolver");
    foreach (var p in problems) Console.WriteLine("  REFUSED " + p);
    if (Environment.GetEnvironmentVariable("BREENCK_VERBOSE") == "1") foreach (var u in unverified) Console.WriteLine("  runtime type, not checked: " + u);
    Console.WriteLine(problems.Count == 0 && compileErrors == 0 ? "AUDIT OK" : $"AUDIT {problems.Count} REFUSED, {compileErrors} COMPILE ERRORS");
    return problems.Count == 0 && compileErrors == 0 ? 0 : 1;
  }
}
