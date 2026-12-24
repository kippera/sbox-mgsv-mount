using FoxEngine.Formats;
using FoxEngine.Mounts;
using Sandbox.Animation;

namespace FoxEngine.Resource;

/// <summary>
/// "player.ag" below a person's model: the player's moveset as an animation graph, for player addons (the soldiers keep
/// "soldier.ag", <see cref="SoldierGraphLoader"/>, which this leaves alone). Built at run time, the same way, from the
/// game's player set (<see cref="PlayerRoles"/>: Snake's snapnon / snaprdy / snapasr / snapdiv clips, "tpp_player" or
/// "gz_player"), decoded for the body it is under; Survive has no such set, so its people have none.
/// <para>
/// Parameters, all set by the addon each frame: <c>stance</c> (stand, crouch, prone); <c>armed</c> (a weapon held
/// ready: the ready idles, and moving in eight directions facing forward); <c>moving</c>; <c>speed</c> (inches a second
/// over the ground); <c>move_x</c>, <c>move_y</c> (that velocity in his own frame: forward, left); <c>aim</c> (0 to 1)
/// with <c>aim_yaw</c> and <c>aim_pitch</c> (degrees from his facing, left and up positive, each to 90: the rifle's aim
/// sheet for standing or crouched, from the spine up; prone has none); <c>look</c>, <c>look_yaw</c>, <c>look_pitch</c> (the head turn, as on the soldiers); <c>action</c> and
/// <c>acting</c> (a move played over the rest: dive, dive_fall, jump, jump_air, fall, land, land_run, dash_stop, roll_l,
/// roll_r; fall and the rolls loop while asked for, the others play once and then hold off until <c>acting</c> drops or
/// <c>action</c> changes, so drop <c>acting</c> for a frame to play one again; one action goes straight into the next
/// one asked for).
/// </para>
/// <para>
/// Moving blends the gaits by speed, each placed at the pace its clip's feet keep (measured from the clip's own root
/// travel, logged per model): standing walk, run and dash; crouched walk and run; the crawl. Armed, the ready moves are
/// each placed at their measured velocity, so the 2D blend picks the right direction and pace. A stance change while
/// standing still plays the game's own move between the two stances (stand, crouch and prone each way), then the new
/// stance; on the move, or when the set lacks that move, it fades straight across. Every clip plays in place: the addon
/// moves him.
/// </para>
/// </summary>
internal sealed class PlayerGraphLoader( CharacterRecipe recipe ) : ResourceLoader<FoxMount>
{
	public const string ChildName = "player.ag";

	/// <summary>The paces the gaits fall back to when a clip doesn't travel (inches a second).</summary>
	const float WalkFallback = 55f, RunFallback = 180f, DashFallback = 260f, CrouchWalkFallback = 40f, CrouchRunFallback = 140f, CrawlFallback = 25f;

	/// <summary>The game's player set for <paramref name="game"/>, or null (Survive).</summary>
	internal static MotionSet SetFor( FoxGame game ) => game switch
	{
		FoxGame.Tpp => MotionCatalog.Find( "tpp_player" ),
		FoxGame.Gz => MotionCatalog.Find( "gz_player" ),
		_ => null,
	};

	/// <summary>Whether a character gets the player graph: a person (a human set) in a game that has the player set.</summary>
	internal static bool Offers( CharacterRecipe recipe, FoxGame game ) => SetFor( game ) is not null && MotionCatalog.ForPeople( MotionCatalog.SetFor( recipe, game ) );

	static readonly string[] Stances = { "stand", "crouch", "prone" };

	protected override object Load()
	{
		var set = SetFor( Host.Game );
		if ( set is null ) return null;
		var geometry = SoldierGraphLoader.RememberedGeometry( recipe.Id ) ?? CharacterLoader.Builders.For( Host ).Build( recipe );
		if ( geometry.IsEmpty ) return null;
		var problems = new List<string>();
		var decoded = Host.Motions.ClipsFor( set, geometry, problems );
		foreach ( var problem in problems.Take( 6 ) ) Log.Warning( $"{Host.LogName}: player graph for {recipe.Id}: {problem}" );

		string model = Path.Substring( 0, Path.Length - ChildName.Length - 1 );
		var skeleton = SoldierGraphLoader.BuildSkeleton( geometry, $"{model}/player.skel" );
		var clips = new Dictionary<string, Clip>( StringComparer.OrdinalIgnoreCase );
		var byRole = new Dictionary<string, AnimationClip>( StringComparer.OrdinalIgnoreCase );
		foreach ( var clip in decoded )
		{
			if ( clip is not { FrameCount: > 0 } || byRole.ContainsKey( clip.Name ) ) continue;
			byRole[clip.Name] = clip;
			if ( !PlayerRoles.IsSheet( clip.Name ) )
				clips[clip.Name] = SoldierGraphLoader.BuildClip( skeleton, geometry, clip, $"{model}/player/{clip.Name}.anim" );
		}
		if ( !clips.ContainsKey( PlayerRoles.Idle ) ) return null;

		// Each loop's pace over the ground (inches a second) and, for the ready moves, which way it goes (forward, left)
		var paces = new Dictionary<string, Vector2>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (role, clip) in byRole )
		{
			if ( !clip.Looping || PlayerRoles.IsSheet( role ) ) continue;
			float speed = MotionLibrary.GroundSpeed( geometry, clip, out var direction ) * Npc.SoldierSettings.Metre;
			if ( float.IsFinite( speed ) && speed > 1f ) paces[role] = new Vector2( direction.Z, direction.X ) * speed;
		}

		// The aim sheets: each frame held, at its column's turn and the pitch its row measures (PlayerRoles.SheetYaw):
		// the line from the right hand to the left, against the centre frame's
		var sheets = new Dictionary<string, List<(Vector2 Angles, Clip Pose)>>();
		int rightHand = SoldierGraphLoader.BoneIndex( geometry, "SKL_023_RHAND" ), leftHand = SoldierGraphLoader.BoneIndex( geometry, SoldierGraphLoader.LeftHand );
		foreach ( var (stance, sheetRole) in new[] { ("stand", PlayerRoles.AimStand), ("crouch", PlayerRoles.AimCrouch) } )
		{
			if ( skeleton.MaskCount == 0 || rightHand < 0 || leftHand < 0 || !byRole.TryGetValue( sheetRole, out var sheet ) || sheet.FrameCount <= PlayerRoles.SheetCentre ) continue;
			var pose = new CharacterPose( geometry, sheet, CharacterPose.RootMotion.InPlace );
			// (pose frames are in s&box's space: X forward, Y left, Z up)
			float Pitch( int f )
			{
				var bones = pose.Model( f );
				var d = bones[leftHand].Position - bones[rightHand].Position;
				return MathF.Atan2( d.Z, MathF.Sqrt( d.X * d.X + d.Y * d.Y ) ) * 180f / MathF.PI;
			}
			float level = Pitch( PlayerRoles.SheetCentre );
			var poses = new List<(Vector2 Angles, Clip Pose)>();
			for ( int f = 0; f < pose.FrameCount && f < PlayerRoles.SheetColumns * PlayerRoles.SheetRows; f++ )
				poses.Add( (new Vector2( PlayerRoles.SheetYaw( f ), Pitch( f ) - level ), SoldierGraphLoader.BuildHeld( skeleton, geometry, pose, f, $"{model}/player/{sheetRole}_{f}.anim" )) );
			if ( poses.Count >= 3 ) sheets[stance] = poses;
		}

		Log.Info( $"FoxEngine: player graph for {model}: {clips.Count} clips of {set.Clips.Count} ({set.Name}), aim sheets {string.Join( ", ", sheets.Select( s => $"{s.Key} {s.Value.Count}" ) )}; paces (in/s) "
			+ string.Join( ", ", new[] { PlayerRoles.Walk, PlayerRoles.Run, PlayerRoles.Dash, PlayerRoles.CrouchWalk, PlayerRoles.CrouchRun, PlayerRoles.Crawl }
				.Where( paces.ContainsKey ).Select( r => $"{r} {paces[r].Length:0}" ) ) );
		// The moves the addon carries him through itself (every clip plays in place): where the game's root goes over
		// each, ten samples "seconds:ahead/left" in inches, so the addon can move him as the feet do
		var travels = new List<string>();
		foreach ( var role in PlayerRoles.Actions )
			if ( byRole.TryGetValue( role, out var action ) && MotionLibrary.TravelText( action, 10, Npc.SoldierSettings.Metre ) is { } text )
				travels.Add( $"{role} ({action.Duration:0.00} s{( action.Looping ? ", a loop" : "" )}) {text}" );
		if ( travels.Count > 0 ) Log.Info( $"FoxEngine: player graph for {model}: root travel (in): {string.Join( "; ", travels )}" );
		return BuildGraph( skeleton, geometry, clips, paces, sheets );
	}

	Graph BuildGraph( Skeleton skeleton, CharacterGeometry geometry, Dictionary<string, Clip> clips, Dictionary<string, Vector2> paces, Dictionary<string, List<(Vector2 Angles, Clip Pose)>> sheets )
	{
		var builder = new GraphBuilder().WithSkeleton( skeleton );
		// Every parameter is declared before the first node: the engine refuses the graph otherwise
		var speed = builder.FloatParameter( "speed", 0, 1000 );
		var moving = builder.BoolParameter( "moving" );
		var moveX = builder.FloatParameter( "move_x", -1000, 1000 );
		var moveY = builder.FloatParameter( "move_y", -1000, 1000 );
		var stance = builder.IdParameter( "stance", Stances );
		var armed = builder.BoolParameter( "armed" );
		var aimYaw = builder.FloatParameter( "aim_yaw", -90, 90 );
		var aimPitch = builder.FloatParameter( "aim_pitch", -90, 90 );
		var aim = builder.FloatParameter( "aim", 0, 1 );
		var lookPitch = builder.FloatParameter( "look_pitch", -90, 90 );
		var lookYaw = builder.FloatParameter( "look_yaw", -180, 180 );
		var look = builder.FloatParameter( "look", 0, 1 );
		var actions = PlayerRoles.Actions.Where( clips.ContainsKey ).ToArray();
		var action = builder.IdParameter( "action", new[] { "none" }.Concat( actions ).ToArray() );
		var acting = builder.BoolParameter( "acting" );

		GraphBuilder.Node Loop( params string[] roles )
		{
			var clip = roles.Select( r => clips.GetValueOrDefault( r ) ).FirstOrDefault( c => c is not null ) ?? clips[PlayerRoles.Idle];
			return builder.Clip( clip, new() { Looping = true, SampleRootMotion = false } );
		}
		float Pace( string role, float fallback ) => paces.TryGetValue( role, out var v ) ? v.Length : fallback;

		var ease = GraphBuilder.Easing.InOutSine;
		var step = new GraphBuilder.TransitionSettings { Duration = 0.3f, BlendEasing = ease };
		var stopped = builder.Not( moving );

		// Standing still and moving are two states, each at its own pace, with a soft fade between them; a stance
		// entered on the move starts moving
		GraphBuilder.Node Moves( GraphBuilder.Node still, GraphBuilder.Node going )
		{
			var machine = builder.StateMachine();
			var stand = machine.AddState( still );
			var walk = machine.AddState( going );
			machine.SetEntryCondition( walk, moving );
			machine.AddTransition( stand, walk, moving, step );
			machine.AddTransition( walk, stand, stopped, step );
			return machine;
		}

		// The gaits on one speed blend, each at its own pace (kept rising: a blend space needs its points in order)
		GraphBuilder.Node Gaits( params (string Role, float Fallback)[] gaits )
		{
			var present = gaits.Where( g => clips.ContainsKey( g.Role ) ).ToArray();
			if ( present.Length == 0 ) return Loop( PlayerRoles.Walk );
			if ( present.Length == 1 ) return Loop( present[0].Role );
			var space = builder.BlendSpace( speed );
			float last = 0f;
			foreach ( var (role, fallback) in present )
			{
				float at = MathF.Max( Pace( role, fallback ), last + 5f );
				space.Add( at, Loop( role ) );
				last = at;
			}
			return space;
		}

		// The ready moves in their eight directions, each at its measured velocity (forward, left); none that travel: the gaits
		GraphBuilder.Node Ready( string still, Func<GraphBuilder.Node> unarmedMoving, params string[] families )
		{
			var points = new List<(Vector2 At, string Role)>();
			foreach ( var family in families )
				foreach ( int d in PlayerRoles.Directions )
				{
					string role = PlayerRoles.Directed( family, d );
					if ( !clips.ContainsKey( role ) || !paces.TryGetValue( role, out var velocity ) ) continue;
					if ( points.Any( p => ( p.At - velocity ).Length < 3f ) ) continue;
					points.Add( (velocity, role) );
				}
			if ( points.Count < 3 ) return Moves( Loop( still ), unarmedMoving() );
			var space = builder.BlendSpace2D( moveX, moveY );
			foreach ( var (at, role) in points ) space.Add( at, Loop( role ) );
			return Moves( Loop( still ), space );
		}

		// (made afresh for each use: a node has one parent)
		GraphBuilder.Node StandGaits() => Gaits( (PlayerRoles.Walk, WalkFallback), (PlayerRoles.Run, RunFallback), (PlayerRoles.Dash, DashFallback) );
		GraphBuilder.Node CrouchGaits() => Gaits( (PlayerRoles.CrouchWalk, CrouchWalkFallback), (PlayerRoles.CrouchRun, CrouchRunFallback) );
		GraphBuilder.Node ProneGaits() => Gaits( (PlayerRoles.Crawl, CrawlFallback) );

		var machine = builder.StateMachine();
		// One state per stance, unarmed and armed
		var states = new Dictionary<(string Stance, bool Armed), GraphBuilder.StateMachineBuilder.State>
		{
			[("stand", false)] = machine.AddState( Moves( Loop( PlayerRoles.Idle ), StandGaits() ) ),
			[("stand", true)] = machine.AddState( Ready( PlayerRoles.ReadyIdle, StandGaits, PlayerRoles.ReadyWalk, PlayerRoles.ReadyRun ) ),
			[("crouch", false)] = machine.AddState( Moves( Loop( PlayerRoles.CrouchIdle ), CrouchGaits() ) ),
			[("crouch", true)] = machine.AddState( Ready( PlayerRoles.CrouchReadyIdle, CrouchGaits, PlayerRoles.CrouchReadyWalk, PlayerRoles.CrouchReadyRun ) ),
			[("prone", false)] = machine.AddState( Moves( Loop( PlayerRoles.ProneIdle, PlayerRoles.CrouchIdle ), ProneGaits() ) ),
			[("prone", true)] = machine.AddState( Ready( PlayerRoles.ProneReadyIdle, ProneGaits, PlayerRoles.ProneReadyCrawl ) ),
		};
		var notArmed = builder.Not( armed );
		var inStance = Stances.ToDictionary( s => s, s => builder.IdCompare( stance, s ) );
		GraphBuilder.Node Wanted( string s, bool withWeapon ) => builder.And( inStance[s], withWeapon ? armed : notArmed );
		// A graph made while he is already crouched, prone or armed (a late joiner's view of him) starts there, not standing
		foreach ( var ((s, withWeapon), state) in states ) machine.SetEntryCondition( state, Wanted( s, withWeapon ) );

		// The game's moves between stances, played standing still
		var moves = new Dictionary<(string From, string To), string>
		{
			[("stand", "crouch")] = PlayerRoles.StandToCrouch, [("crouch", "stand")] = PlayerRoles.CrouchToStand,
			[("crouch", "prone")] = PlayerRoles.CrouchToProne, [("prone", "crouch")] = PlayerRoles.ProneToCrouch,
			[("stand", "prone")] = PlayerRoles.StandToProne, [("prone", "stand")] = PlayerRoles.ProneToStand,
		};
		var across = new GraphBuilder.TransitionSettings { Duration = 0.4f, BlendEasing = ease };
		var into = new GraphBuilder.TransitionSettings { Duration = 0.2f, BlendEasing = ease };
		var between = new Dictionary<(string From, string To), GraphBuilder.StateMachineBuilder.State>();
		foreach ( var ((from, to), role) in moves )
			if ( clips.TryGetValue( role, out var clip ) )
				between[(from, to)] = machine.AddState( builder.Clip( clip, new() { Looping = false, SampleRootMotion = false } ) );

		foreach ( var ((fromStance, fromArmed), from) in states )
			foreach ( var ((toStance, toArmed), to) in states )
			{
				if ( from == to ) continue;
				var wanted = Wanted( toStance, toArmed );
				if ( fromStance == toStance ) { machine.AddTransition( from, to, wanted, step ); continue; }
				if ( between.TryGetValue( (fromStance, toStance), out var move ) )
				{
					// Still: through the game's move (entered once, whichever way he'll hold the weapon after it); moving: straight across
					if ( toArmed == fromArmed ) machine.AddTransition( from, move, builder.And( inStance[toStance], stopped ), into );
					machine.AddTransition( from, to, builder.And( wanted, moving ), across );
				}
				else machine.AddTransition( from, to, wanted, across );
			}
		foreach ( var ((fromStance, toStance), move) in between )
		{
			// The move done: into the stance it ends in; moving off meanwhile, or asked for another stance: straight there
			foreach ( bool withWeapon in new[] { false, true } )
			{
				machine.AddTransition( move, states[(toStance, withWeapon)], builder.And( Wanted( toStance, withWeapon ), moving ), across );
				machine.AddTransition( move, states[(toStance, withWeapon)], builder.And( Wanted( toStance, withWeapon ), machine.Completed( move, 0.2f ) ), into );
			}
			foreach ( var other in Stances )
				if ( other != toStance )
					foreach ( bool withWeapon in new[] { false, true } )
						machine.AddTransition( move, states[(other, withWeapon)], Wanted( other, withWeapon ), across );
		}

		GraphBuilder.Node output = machine;

		// Aim: the stance's sheet of held frames on a 2D blend over where the target is, from the spine up in model space;
		// prone, nothing over the ready idle and crawl (the game's prone sheet makes no grid)
		if ( sheets.Count > 0 )
		{
			var aiming = builder.StateMachine();
			var sheetStates = new Dictionary<string, GraphBuilder.StateMachineBuilder.State>();
			foreach ( var s in Stances )
			{
				if ( sheets.GetValueOrDefault( s ) is not { } poses ) { sheetStates[s] = aiming.AddOffState(); continue; }
				var space = builder.BlendSpace2D( aimYaw, aimPitch );
				foreach ( var (angles, pose) in poses ) space.Add( angles, builder.Clip( pose, new() { Looping = true, SampleRootMotion = false } ) );
				sheetStates[s] = aiming.AddState( space );
			}
			foreach ( var (fromStance, from) in sheetStates )
				foreach ( var (toStance, to) in sheetStates )
					if ( from != to ) aiming.AddTransition( from, to, inStance[toStance], across );
			output = builder.Layers( output ).AddLayer( aiming, new()
			{
				Weight = aim, BoneMask = builder.BoneMask( SoldierGraphLoader.UpperBody ), BlendMode = GraphBuilder.LayerBlendMode.Overlay, IgnoreEvents = true,
			} );
		}

		// Head: as the soldiers' (SoldierGraphLoader): a look-at chain measured from his facing, pitch negated for the node
		int head = SoldierGraphLoader.HeadBones.Select( b => SoldierGraphLoader.BoneIndex( geometry, b ) ).FirstOrDefault( i => i > 0, -1 );
		if ( head > 0 )
		{
			var chain = new List<GraphBuilder.LookAtBone> { new( geometry.Bones[head].Name, 1f ) };
			if ( SoldierGraphLoader.BoneIndex( geometry, SoldierGraphLoader.NeckBone ) > 0 ) chain.Add( new( SoldierGraphLoader.NeckBone, 0.5f ) );
			output = builder.LookAt( output, builder.Negate( lookPitch ), lookYaw, new()
			{
				ReferenceBone = SoldierGraphLoader.LookReference( geometry ), Bones = chain, Weight = look, YawLimit = 75, PitchLimit = 45,
			} );
		}

		// Actions over the rest: one state per role, entered while "acting" with "action" set to it; each goes straight
		// into the next one asked for (a jump into the fall into the landing). A loop plays until dropped; a one-shot
		// also ends as it completes, and is then held done (nothing over the stance) until "acting" drops or "action"
		// changes: to play the same one again, drop "acting" for a frame
		if ( actions.Length > 0 )
		{
			var layer = builder.StateMachine();
			var off = layer.AddOffState();
			var fadeIn = new GraphBuilder.TransitionSettings { Duration = 0.15f, BlendEasing = ease };
			var fadeOut = new GraphBuilder.TransitionSettings { Duration = 0.25f, BlendEasing = ease };
			var chained = new GraphBuilder.TransitionSettings { Duration = 0.12f, BlendEasing = ease };
			bool Loops( string role ) => Array.IndexOf( PlayerRoles.ActionLoops, role ) >= 0;
			var playing = actions.ToDictionary( r => r, r => layer.AddState( builder.Clip( clips[r], new() { Looping = Loops( r ), SampleRootMotion = false } ) ) );
			var done = actions.Where( r => !Loops( r ) ).ToDictionary( r => r, r => layer.AddOffState() );
			var chosen = actions.ToDictionary( r => r, r => builder.IdCompare( action, r ) );
			var enter = actions.ToDictionary( r => r, r => builder.And( acting, chosen[r] ) );
			var dropped = actions.ToDictionary( r => r, r => builder.Or( builder.Not( acting ), builder.Not( chosen[r] ) ) );
			foreach ( var role in actions )
			{
				layer.AddTransition( off, playing[role], enter[role], fadeIn );
				foreach ( var next in actions )
					if ( next != role ) layer.AddTransition( playing[role], playing[next], enter[next], chained );
				layer.AddTransition( playing[role], off, dropped[role], fadeOut );
				if ( !done.TryGetValue( role, out var finished ) ) continue;
				layer.AddTransition( playing[role], finished, layer.Completed( playing[role], 0.25f ), fadeOut );
				foreach ( var next in actions )
					if ( next != role ) layer.AddTransition( finished, playing[next], enter[next], fadeIn );
				layer.AddTransition( finished, off, dropped[role], new GraphBuilder.TransitionSettings { Duration = 0.01f } );
			}
			output = builder.Layers( output ).AddLayer( layer, new() { Weight = builder.Constant( 1f ), IgnoreEvents = true } );
		}

		return builder.Create( output, Path );
	}
}
