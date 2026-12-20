using System.Threading.Tasks;
using FoxEngine.Formats;
using FoxEngine.Mounts;

namespace FoxEngine.Effects;

/// <summary>Limits and switches for effects (set by the games' console variables, see <see cref="SurviveEffects"/>).</summary>
public static class FoxEffectSettings
{
	/// <summary>Effects are drawn at all.</summary>
	public static bool Enabled { get; set; } = true;

	/// <summary>Each effect started is logged with what it left out.</summary>
	public static bool Debug { get; set; }

	/// <summary>Particles one effect may have alive at once (shared fairly between its shapes, see <see cref="VfxPlayback"/>).</summary>
	public static int MaxPerEffect { get; set; } = 160;

	/// <summary>Particles every effect together may have alive at once.</summary>
	public static int MaxTotal { get; set; } = 1500;

	/// <summary>Largest flipbook texture loaded, pixels across (its cells are cut from it).</summary>
	public const int MaxTextureSize = 1024;

	/// <summary>Most texture cells one shape shows: a longer flipbook plays every n-th cell, a random pick picks among the first ones.</summary>
	public const int MaxCells = 16;
}

/// <summary>
/// Effects ready to play, per mount and name: the .vfx read and prepared (<see cref="VfxEffect"/>), each sprite shape's
/// texture converted and cut into its flipbook cells, each model shape's model path. Reading and cutting run on a worker
/// (never waited on: <see cref="Get"/> returns null until it is done, as the creature sounds do); the engine textures and
/// models are made on the main thread when a particle first needs them, and kept (shared by every effect using the
/// same texture and grid).
/// </summary>
internal static class FoxEffectLibrary
{
	/// <summary>A sprite shape's texture cells (one when it has no grid), made into engine textures as they are first needed.</summary>
	internal sealed class Cells
	{
		public byte[][] Dds;
		Texture[] textures;

		public int Count => Dds.Length;

		public Texture Get( int cell )
		{
			if ( Dds.Length == 0 ) return null;
			textures ??= new Texture[Dds.Length];
			cell = Math.Clamp( cell, 0, Dds.Length - 1 );
			if ( textures[cell] is null && Dds[cell] is not null )
			{
				try { textures[cell] = Sandbox.Mounting.TextureLoader.FromDds( Dds[cell] ); }
				catch ( Exception ) { Dds[cell] = null; }
			}
			return textures[cell];
		}
	}

	internal sealed class Prepared
	{
		public FoxMount Mount;
		public VfxEffect Effect;
		public readonly Dictionary<VfxShape, Cells> Textures = new();
		public readonly Dictionary<VfxShape, string> ModelPaths = new();
		/// <summary>Shapes that can't be drawn as meant (a normal map in a format that can't be whitened): left out.</summary>
		public readonly HashSet<VfxShape> Hidden = new();
		readonly Dictionary<string, Model> models = new();

		/// <summary>A model shape's model (loaded on first use, on the calling thread); null when it has none or it won't load.</summary>
		public Model LoadModel( VfxShape shape )
		{
			if ( !ModelPaths.TryGetValue( shape, out var path ) ) return null;
			if ( !models.TryGetValue( path, out var model ) )
			{
				try { model = Sandbox.Model.Load( path ); }
				catch ( Exception ) { model = null; }
				if ( model is { IsError: true } ) model = null;
				models[path] = model;
			}
			return model;
		}
	}

	sealed class Entry
	{
		public Task<Prepared> Task;
		public Prepared Ready;
		public string Problem;
		public FileIndex Files;
	}

	static readonly Dictionary<string, Entry> entries = new( StringComparer.OrdinalIgnoreCase );
	static readonly Dictionary<string, (FileIndex Files, VfxCatalog Catalog)> catalogs = new();
	static readonly Dictionary<string, byte[][]> cutTextures = new();
	static readonly Dictionary<string, Cells> cells = new();
	static readonly object gate = new();

	/// <summary>
	/// The effect ready to play, or null while it loads (the load starts here) or when it can't be played (then
	/// <paramref name="problem"/> says why).
	/// </summary>
	internal static Prepared Get( FoxMount mount, string name, out string problem )
	{
		problem = null;
		if ( mount is null || !mount.IsMounted || mount.Files is null || mount.Packages is null ) { problem = "game not mounted"; return null; }
		string key = mount.Ident + ":" + name;
		lock ( gate )
		{
			var files = mount.Files;
			if ( entries.TryGetValue( key, out var entry ) && entry.Files != files )
			{
				entries.Remove( key );
				entry = null;
			}
			if ( entry is null )
			{
				entry = new Entry { Files = files };
				entry.Task = GameTask.RunInThreadAsync( () => Prepare( mount, files, name ) );
				entries[key] = entry;
				return null;
			}
			if ( entry.Ready is not null || entry.Problem is not null )
			{
				problem = entry.Problem;
				return entry.Ready;
			}
			if ( !entry.Task.IsCompleted ) return null;
			if ( entry.Task.IsFaulted || entry.Task.Result is null )
			{
				entry.Problem = entry.Task.Exception?.InnerException?.Message ?? "no such effect";
				problem = entry.Problem;
				return null;
			}
			entry.Ready = entry.Task.Result;
			// Textures are shared between effects by path and grid
			foreach ( var shape in entry.Ready.Effect.Shapes )
			{
				if ( !entry.Ready.Textures.TryGetValue( shape, out var mine ) ) continue;
				string textureKey = TextureKey( mount, shape );
				if ( cells.TryGetValue( textureKey, out var shared ) ) entry.Ready.Textures[shape] = shared;
				else cells[textureKey] = mine;
			}
			return entry.Ready;
		}
	}

	/// <summary>Starts loading effects ahead of their first use (a creature spawning loads what it may play).</summary>
	internal static void Preload( FoxMount mount, IEnumerable<string> names )
	{
		foreach ( var name in names ) Get( mount, name, out _ );
	}

	static string TextureKey( FoxMount mount, VfxShape shape ) =>
		$"{mount.Ident}:{shape.Material.Texture}:{shape.Columns}x{shape.Rows}{( shape.Material.NormalMap ? ":white" : "" )}";

	static VfxCatalog CatalogFor( FoxMount mount, FileIndex files )
	{
		lock ( catalogs )
		{
			if ( catalogs.TryGetValue( mount.Ident, out var known ) && known.Files == files ) return known.Catalog;
			var catalog = new VfxCatalog( mount.Packages );
			catalogs[mount.Ident] = (files, catalog);
			return catalog;
		}
	}

	/// <summary>Worker: reads the effect, measures its shapes' peaks, converts and cuts its textures, finds its models.</summary>
	static Prepared Prepare( FoxMount mount, FileIndex files, string name )
	{
		var catalog = CatalogFor( mount, files );
		var effect = catalog.Load( name );
		if ( effect is null ) return null;
		VfxPlayback.MeasurePeaks( effect );
		var prepared = new Prepared { Mount = mount, Effect = effect };
		var library = new TextureLibrary( files, mount.Packages );
		foreach ( var shape in effect.Shapes )
		{
			if ( shape.Kind is VfxShapeKind.Sprite or VfxShapeKind.Plane && shape.Material?.Texture is { } texture )
			{
				string key = TextureKey( mount, shape );
				byte[][] cut;
				lock ( cutTextures ) cutTextures.TryGetValue( key, out cut );
				if ( cut is null )
				{
					try
					{
						var source = VfxCatalog.FindTexture( files, mount.Packages, texture );
						var dds = source is null ? null : library.ToDds( source, FoxEffectSettings.MaxTextureSize, out _ );
						// A liquid's normal map: only its alpha is the shape, drawn white and tinted by the particle
						if ( dds is not null && shape.Material.NormalMap )
						{
							dds = DdsCells.WhiteWithAlpha( dds );
							if ( dds is null )
							{
								effect.Notes.Add( $"{shape}: normal map {texture} in a format that can't be whitened; left out" );
								prepared.Hidden.Add( shape );
								continue;
							}
						}
						if ( dds is not null ) cut = shape.Columns * shape.Rows > 1 ? DdsCells.Cut( dds, shape.Columns, shape.Rows ) ?? new[] { dds } : new[] { dds };
					}
					catch ( Exception e )
					{
						effect.Notes.Add( $"{shape}: texture {texture} didn't load: {e.Message}" );
					}
					if ( cut is not null ) lock ( cutTextures ) cutTextures[key] = cut;
				}
				if ( cut is null ) effect.Notes.Add( $"{shape}: texture {texture} not found; drawn plain" );
				prepared.Textures[shape] = new Cells { Dds = cut ?? Array.Empty<byte[]>() };
			}
			else if ( shape.Kind == VfxShapeKind.Model && shape.Model != 0 )
			{
				var file = catalog.FindModel( shape.Model );
				if ( file is null ) effect.Notes.Add( $"{shape}: model {shape.Model:x16} not found" );
				else prepared.ModelPaths[shape] = $"mount://{mount.Ident}/{PropCatalog.ResourcePath( file.Path, file.Named )}.vmdl";
			}
		}
		return prepared;
	}
}
