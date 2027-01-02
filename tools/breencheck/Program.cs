using System.Reflection;
using Breen;
// usage: breenck <managed dir> <extra dll>... -- <scripts dir>
var managed = args[0];
int sep = Array.IndexOf(args, "--");
var extra = args[1..sep]; var assets = args[sep + 1];
// BREENCK_JOIN=1: the scripts as the mount gives them to the engine, one file (Code/Player/PlayerScript.cs)
if (Environment.GetEnvironmentVariable("BREENCK_JOIN") == "1") {
  var joined = Path.Combine(AppContext.BaseDirectory, "joined"); Directory.CreateDirectory(joined);
  var script = new FoxEngine.Player.PlayerScript(Directory.GetFiles(assets, "*.csx").Select(f => (Path.GetFileName(f), File.ReadAllText(f))));
  File.WriteAllText(Path.Combine(joined, "mgsv_player.csx"), script.Source);
  assets = joined;
}
var dirs = new List<string> { managed }; dirs.AddRange(extra.Select(Path.GetDirectoryName));
AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
  var n = new AssemblyName(e.Name).Name + ".dll";
  foreach (var d in dirs) { var p = Path.Combine(d, n); if (File.Exists(p)) return Assembly.LoadFrom(p); }
  return null; };
var loaded = new List<Assembly>();
foreach (var a in new[] { "Sandbox.System", "Sandbox.Reflection", "Sandbox.Engine", "Sandbox.Filesystem", "Sandbox.Mounting", "Sandbox.UI" })
  loaded.Add(Assembly.LoadFrom(Path.Combine(managed, a + ".dll")));
foreach (var x in extra) loaded.Add(Assembly.LoadFrom(x));
var extTypes = new List<Type> { typeof(Enumerable) };
foreach (var a in loaded) { Type[] ts; try { ts = a.GetTypes(); } catch (ReflectionTypeLoadException ex) { ts = ex.Types.Where(t => t != null).ToArray(); }
  foreach (var t in ts) { try { if (t.IsPublic && t.IsAbstract && t.IsSealed && !t.IsGenericType && t.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false)) extTypes.Add(t); } catch { } } }
Console.WriteLine($"extension types: {extTypes.Count}");
IResolver resolver = new CheckResolver();
bool engineNames = Environment.GetEnvironmentVariable("BREENCK_ENGINE") == "1" && Environment.GetEnvironmentVariable("BREENCK_ENGINE_NAMES") == "1";
if (Environment.GetEnvironmentVariable("BREENCK_ENGINE") == "1") {
  var engineAsm = loaded.First(a => a.GetName().Name == "Sandbox.Engine");
  var tlType = loaded.Select(a => a.GetType("Sandbox.Internal.TypeLibrary")).First(t => t != null);
  var lib = Activator.CreateInstance(tlType, BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic, null, new object[] { null }, null);
  try { tlType.GetMethod("AddIntrinsicTypes", BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)?.Invoke(lib, null); } catch (Exception e) { Console.WriteLine("AddIntrinsicTypes: " + (e.InnerException ?? e).Message); }
  var add = tlType.GetMethod("AddAssembly", BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
  // A mount's assembly (one under <s&box>/mounts/) is enrolled as the engine does it, through Mounting.Directory:
  // game code gets only the types the mount marks (components, [Library] types), not the whole assembly
  var mountAsms = loaded.Where(a => a.Location.Replace("\\", "/").Contains("/mounts/")).ToList();
  foreach (var a in loaded.Except(mountAsms)) { try { add.Invoke(lib, new object[] { a, a.GetName().Name.StartsWith("package.") }); } catch (Exception e) { Console.WriteLine("AddAssembly " + a.GetName().Name + ": " + (e.InnerException ?? e).Message); } }
  if (mountAsms.Count > 0) {
    var dirType = loaded.Select(a => a.GetType("Sandbox.Mounting.Directory")).First(t => t != null);
    var flags = BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    foreach (var a in mountAsms) {
      try { dirType.GetMethod("AddTypeAssembly", flags).Invoke(null, new object[] { a, false }); Console.WriteLine("mount types: " + a.GetName().Name); }
      catch (Exception e) { Console.WriteLine("AddTypeAssembly " + a.GetName().Name + ": " + (e.InnerException ?? e).Message); }
    }
    try { dirType.GetMethod("AddTypesTo", flags).Invoke(null, new object[] { lib }); }
    catch (Exception e) { Console.WriteLine("AddTypesTo: " + (e.InnerException ?? e).Message); }
  }
  var rt = engineAsm.GetType("Sandbox.TypeLibraryScriptResolver");
  var engineResolver = Activator.CreateInstance(rt, BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic, null, new object[] { lib }, null);
  // BREENCK_ENGINE_NAMES=1: names too from the engine's resolver alone, as the scripts get them at run time. Only the
  // types in the game's type library are there: of a mount's, only those it marks (an enum it declares unmarked, such
  // as FoxEngine.Npc.MgsvStance, is refused however it is spelt: "Type 'FoxEngine' is unavailable." where it fails a
  // method's compile, which this pass sees; "Name 'FoxEngine' is unavailable in this script module." where Breen links
  // it as the line runs, which only the audit sees)
  resolver = engineNames ? (IResolver)engineResolver : new MixedResolver(new CheckResolver(), engineResolver);
  EngineResolver.Instance = engineResolver;
  Console.WriteLine("using the engine's TypeLibraryScriptResolver" + (engineNames ? " for names too" : ""));
}
var opts = new ScriptSystemOptions {
  ExtensionTypes = extTypes,
  GlobalStaticTypes = new[] { loaded.Select(a => a.GetType("Sandbox.Internal.GlobalGameNamespace")).First(t => t != null) },
  Resolver = resolver,
  // The engine's own ScriptSystem has only "Sandbox" (the rest come through its resolver's fallback)
  DefaultNamespaces = engineNames ? new[] { "Sandbox" } : new[] { "System", "System.Collections.Generic", "System.Linq", "System.Threading.Tasks", "Sandbox", "Sandbox.UI", "Sandbox.Diagnostics" },
};
if (Environment.GetEnvironmentVariable("BREENCK_AUDIT") == "1" && EngineResolver.Instance != null)
  return Audit.Run(assets, managed, extra, loaded, (IResolver)EngineResolver.Instance);
var dumpType = Environment.GetEnvironmentVariable("BREENCK_MEMBERS");
if (!string.IsNullOrEmpty(dumpType) && EngineResolver.Instance != null) {
  foreach (var tn in dumpType.Split(',')) {
    var t = loaded.Select(a => a.GetType(tn)).FirstOrDefault(x => x != null);
    if (t == null) { Console.WriteLine("no type " + tn); continue; }
    var list = new List<MemberInfo>(); ((IResolver)EngineResolver.Instance).GetMembers(t, list);
    Console.WriteLine($"{tn}: {list.Count} members: " + string.Join(", ", list.Select(m => m.Name).Distinct().OrderBy(x => x)));
  }
  return 0;
}
var sys = new ScriptSystem(opts);
// Every method body is compiled now (DeferMethodBodies = false). The engine compiles each one when it first runs, and
// a name it refuses in that compile (a refused type in a declaration) fails the whole method, every call ("Exception
// when calling 'Update'"): here it fails the prepare instead, with the same message. A name Breen links only when its
// line runs ("Name 'FoxEngine' is unavailable in this script module.") compiles fine and isn't seen here: the audit
// (BREENCK_AUDIT) is the gate for those
var mod = new ScriptModule(sys, () => { }, () => { }, new ScriptAssemblyOptions { Name = "package.local.mgsvplayercheck", DeferMethodBodies = Environment.GetEnvironmentVariable("BREENCK_DEFER") == "1" }, "local.mgsvplayercheck");
var files = Directory.GetFiles(assets, "*.csx", SearchOption.AllDirectories).OrderBy(f => f).ToList();
var changes = files.Select(f => ScriptFileChange.AddFile(f, Path.GetRelativePath(assets, f).Replace("\\", "/").ToLowerInvariant())).ToList();
int errors = 0;
try {
  var prep = mod.PrepareBatch(changes, CancellationToken.None);
  foreach (var d in prep.Diagnostics) { Console.WriteLine($"{d.FilePath}({d.Line},{d.Column}): {d.Severity} {d.Code}: {d.Message}"); if (d.Severity == Severity.Error) errors++; }
  Console.WriteLine($"prepared: {prep.Types?.Count ?? 0} types");
  foreach (var t in prep.Types ?? Array.Empty<Type>()) Console.WriteLine("  type " + t.FullName + " : " + t.BaseType?.FullName);
  if (errors == 0) {
    mod.Publish(prep, CancellationToken.None);
    // A script method meant to implement an engine interface method that the engine still maps to the interface's own
    // (default) body: Breen didn't bridge it (a ref/out parameter does that), so the engine never calls it
    foreach (var t in prep.Types ?? Array.Empty<Type>()) {
      Type[] ifaces; try { ifaces = t.GetInterfaces(); } catch { continue; }
      foreach (var i in ifaces) {
        if (i.Assembly == t.Assembly) continue;
        InterfaceMapping map; try { map = t.GetInterfaceMap(i); } catch { continue; }
        for (int k = 0; k < map.InterfaceMethods.Length; k++) {
          var im = map.InterfaceMethods[k]; var target = map.TargetMethods[k];
          if (target == null || target.DeclaringType != i) continue;
          bool declared = t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Any(m => m.Name == im.Name && m.GetParameters().Length == im.GetParameters().Length);
          if (!declared) continue;
          Console.WriteLine($"{t.FullName}.{im.Name}: not called by the engine: it doesn't implement {i.FullName}.{im.Name} (a ref or out parameter can't be bridged)");
          errors++;
        }
      }
    }
    // The editor analysis is left to the first pass: with the engine's names alone it finds false ambiguities (a
    // script's IPlayerEvents against Sandbox's, from the engine resolver's catalog fallback)
    if (!engineNames) foreach (var f in files) {
      var id = Path.GetRelativePath(assets, f).Replace("\\", "/").ToLowerInvariant();
      var doc = ScriptDocument.ReadFile(f, id);
      foreach (var d in doc.Diagnostics) { Console.WriteLine($"parse {id}({d.Line},{d.Column}): {d.Severity} {d.Code}: {d.Message}"); if (d.Severity == Severity.Error) errors++; }
      Breen.Analysis an0 = null; try { an0 = mod.Analyze(doc); } catch (Exception e) { Console.WriteLine($"{id}: analyze threw {e.GetType().Name}: {e.Message}"); errors++; }
      if (an0 != null) foreach (var d in an0.Diagnostics) Console.WriteLine($"[analyze] {id}({d.Line},{d.Column}): {d.Severity} {d.Code}: {d.Message}");
      var an = mod.AnalyzeEditor(doc, Array.Empty<EditorInput>());
      foreach (var d in an.Diagnostics) { Console.WriteLine($"{id}({d.Line},{d.Column}): {d.Severity} {d.Code}: {d.Message}"); if (d.Severity == Severity.Error) errors++; }
    }
  }
} catch (Exception e) { for (var x = e; x != null; x = x.InnerException) Console.WriteLine("EXCEPTION " + x.GetType() + ": " + x.Message + (x is ScriptException se ? " code=" + se.Code : "") + "\n" + x.StackTrace?.Split((char)10).Take(12).Aggregate((a,b)=>a+(char)10+b)); errors++;
  // Breen's message has no line: the audit's REFUSED lines give it
  if (engineNames) Console.WriteLine("(the engine exposure audit names the line of a refused type or member)"); }
foreach (var d in mod.Diagnostics) Console.WriteLine($"module: {d.FilePath}({d.Line},{d.Column}): {d.Severity} {d.Message}");
Console.WriteLine("loadpaths: " + sys.LoadPaths);
Console.WriteLine(errors == 0 ? "BREEN OK" : $"BREEN {errors} ERRORS");
return errors == 0 ? 0 : 1;

sealed class CheckResolver : IResolver, IScriptTypeResolver
{
  readonly DefaultResolver inner = new DefaultResolver();
  const BindingFlags Pub = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
  // Roughly the engine's whitelist: the game's own types and System's, nothing from the engine's private libraries
  public Type ResolveType(string name, ResolveFilter filter)
  {
    var t = inner.ResolveType(name, filter);
    if (t == null) return null;
    var ns = t.Namespace ?? "";
    var asm = t.Assembly.GetName().Name ?? "";
    bool ok = (ns.Length == 0 || ns == "Sandbox" || ns.StartsWith("Sandbox.") || ns == "System" || ns.StartsWith("System.") || ns == "FoxEngine" || ns.StartsWith("FoxEngine.")) && !asm.StartsWith("NLog") && !asm.StartsWith("Microsoft.");
    if (!ok) Console.WriteLine($"  (resolver: {name} -> {t.FullName} in {asm}: refused)");
    return ok ? t : null;
  }
  public Type ResolveTypeFallback(string name, ResolveFilter filter) => null;
  public void GetMembers(Type type, List<MemberInfo> members) => inner.GetMembers(type, members);
  public void GetBaseMembers(Type type, List<MemberInfo> members)
  {
    foreach (var m in type.GetMembers(Pub | BindingFlags.NonPublic))
    {
      bool ok = m switch {
        MethodBase mb => mb.IsPublic || mb.IsFamily || mb.IsFamilyOrAssembly,
        FieldInfo f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly,
        PropertyInfo pi => (pi.GetMethod ?? pi.SetMethod) is { } a && (a.IsPublic || a.IsFamily || a.IsFamilyOrAssembly),
        EventInfo ei => ei.AddMethod is { } a2 && (a2.IsPublic || a2.IsFamily),
        _ => false };
      if (ok) members.Add(m);
    }
  }
  public IEnumerable<Type> GetMarkerInterfaces(Type type, IReadOnlySet<string> names) => Array.Empty<Type>();
}

static class EngineResolver { public static object Instance; }

/// Type names from CheckResolver (the engine's own index, without the engine's type whitelist, finds false ambiguities);
/// members, base members, operations and marker interfaces from the engine's TypeLibraryScriptResolver
sealed class MixedResolver : IResolver, IScriptTypeResolver, IBindingResolver
{
  readonly CheckResolver names; readonly object engine;
  public MixedResolver(CheckResolver names, object engine) { this.names = names; this.engine = engine; }
  public Type ResolveType(string name, ResolveFilter filter) => names.ResolveType(name, filter) ?? ((IResolver)engine).ResolveType(name, filter);
  public Type ResolveTypeFallback(string name, ResolveFilter filter) => ((IResolver)engine).ResolveTypeFallback(name, filter);
  public void GetMembers(Type type, List<MemberInfo> members) => ((IResolver)engine).GetMembers(type, members);
  public void GetBaseMembers(Type type, List<MemberInfo> members) => ((IScriptTypeResolver)engine).GetBaseMembers(type, members);
  public IEnumerable<Type> GetMarkerInterfaces(Type type, IReadOnlySet<string> n) => ((IScriptTypeResolver)engine).GetMarkerInterfaces(type, n);
  public Binding ResolveOperation(ref OperationRequest request) => ((IBindingResolver)engine).ResolveOperation(ref request);
}
