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
/// with <c>aim_yaw</c> and <c>aim_pitch</c> (degrees from his facing, left and up positive: the weapon's aim sheet,
/// standing or crouched from the spine up, yaw 90 to -90 and pitch 75 to -75; prone over his whole body while he lies
/// still, yaw 180 to -180, rolling onto his side and back, and pitch 75 to -30, Ground Zeroes' 75 to 0; see
/// <see cref="PlayerRoles.SheetColumns"/>); <c>weapon</c> (how he holds it: rifle, the default, handgun, smg,
/// shotgun, machinegun, missile, throw, shield, those the set has clips for; <see cref="PlayerHolds"/>: its arms over the
/// ready idles and moves, its aim sheets, its prone poses); <c>look</c>, <c>look_yaw</c>, <c>look_pitch</c> (the head turn, as on the soldiers); <c>action</c> and
/// <c>acting</c> (a move played over the rest: dive, dive_fall, jump, jump_air, fall, land, land_run, dash_stop, roll_l,
/// roll_r, and in The Phantom Pain the box's own, box_in to box_smoke_end, below with <c>item</c>; the moves of close combat, cqc_grab to cqc_throw_right (<see cref="CqcMoves"/>); fall, the rolls,
/// box_dive_slide and box_smoke loop while asked for, the others play once and then hold off until <c>acting</c> drops or
/// <c>action</c> changes, so drop <c>acting</c> for a frame to play one again; one action goes straight into the next
/// one asked for); <c>seat</c> (none, or how he sits in one of the game's vehicles: sit_drive, sit_ride, sit_rear_l,
/// sit_rear_r, sit_truck, sit_truck_ride, sit_gun, sit_heli, sit_walker, sit_horse, as
/// <see cref="Npc.MgsvVehicle.PlayerSeat"/> gives it for his chair: Snake's own loop there, placed so his origin is the
/// chair, over everything else) with <c>seat_gait</c> (<see cref="Npc.MgsvVehicle.SeatGait"/>: the Walker Gear's and
/// D-Horse's pace, which his loops on them follow).
/// </para>
/// <para>
/// <c>item</c> (none, box or cigar, those the set has clips for: The Phantom Pain both, Ground Zeroes neither, its player
/// archive having no snapbox or snapcig clip), over the stance machine as the seat is (a seat over it; aim, head and
/// actions still over both; aim is the addon's to drop). The box (snapbox, player2_cbox and player2_resident): by
/// <c>stance</c>, still and moving on <c>speed</c>, standing (s_idl, s_wk_lp, s_rn_lp), crouched (q_idl, sitting
/// lower than his own crouch, the waist 7 in up; q_wk_lp, q_rn_lp) and prone (c_idl, c_lp: measured prone, the waist 7 in up and the
/// head 13 as his own prone idle), each gait at the pace its feet keep (his own gaits': 49 and 190, 29 and 129, 55 in a
/// second), the game's moves between stand and crouch and crouch and prone standing still (s_2q, q_2s, q_2c, 2c_q);
/// <c>armed</c> doesn't change it. Its moves are actions: box_in (q_st, 0.55 s, from his crouch), box_out (q_ed,
/// 0.67 s, to his crouch), box_dive and box_dive_land (s_div_st, s_div_ed: 0.67, 1.08 s, standing to flat and back up)
/// with box_dive_slide between them (s_div_lp, a 1.33 s loop, flat and in place, for as long as the game slides him),
/// box_crouch_dive (q_div, 1.92 s, ends prone), box_prone_dive (c_div, 2 s), box_pop_out and
/// box_crouch_pop_out (s_fre_st, q_fre_st: 0.33, 0.43 s, standing up out of it), box_smoke_start, box_smoke (a loop) and
/// box_smoke_end (q_smk_*: 1.17, 3, 1 s). The cigar (snapcig, player2_resident and player2_timecigarette), standing or
/// crouched: set to cigar, the lighting (s_st, q_st, 2.5 s), then the loop (s_idl, q_idl, 10.08 s); back to none while
/// still, putting it away (s_ed, q_ed, 5.08 s), then the stance machine (moving off cuts it short). Prone the cigar plays
/// nothing of its own. Clips run at 60 frames a second; the right wrist (SKL_023_RHAND) is at the mouth (within 10 in
/// of the head) in frames 0-68, 293-381 and 560-604 of the standing loop, 0-68, 293-380 and 560-604 crouched, from 122
/// (standing) and 127 (crouched) to the end of the lighting, and only in the first 5 frames of putting it away crouched.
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

	/// <summary>A box gait's fallback pace: his own gait's.</summary>
	static float BoxFallback( string role ) => role switch
	{
		PlayerRoles.BoxWalk => WalkFallback, PlayerRoles.BoxRun => RunFallback, PlayerRoles.BoxCrouchWalk => CrouchWalkFallback,
		PlayerRoles.BoxCrouchRun => CrouchRunFallback, _ => CrawlFallback,
	};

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
		var skeleton = BuildSkeleton( geometry, $"{model}/player.skel" );
		var clips = new Dictionary<string, Clip>( StringComparer.OrdinalIgnoreCase );
		var byRole = new Dictionary<string, AnimationClip>( StringComparer.OrdinalIgnoreCase );
		foreach ( var clip in decoded )
		{
			if ( clip is not { FrameCount: > 0 } || byRole.ContainsKey( clip.Name ) ) continue;
			byRole[clip.Name] = clip;
			if ( !PlayerRoles.IsPose( clip.Name ) )
				clips[clip.Name] = SoldierGraphLoader.BuildClip( skeleton, geometry, clip, $"{model}/player/{clip.Name}.anim" );
		}
		if ( !clips.ContainsKey( PlayerRoles.Idle ) ) return null;

		// Each loop's pace over the ground (inches a second) and, for the ready moves, which way it goes (forward, left)
		var paces = new Dictionary<string, Vector2>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (role, clip) in byRole )
		{
			if ( !clip.Looping || PlayerRoles.IsPose( role ) ) continue;
			float speed = MotionLibrary.GroundSpeed( geometry, clip, out var direction ) * Npc.SoldierSettings.Metre;
			if ( float.IsFinite( speed ) && speed > 1f ) paces[role] = new Vector2( direction.Z, direction.X ) * speed;
		}

		// Each kind of weapon's poses (PlayerHolds: its arms over the ready idles and moves, its aim sheets, prone), each held
		var holds = skeleton.MaskCount > 0 ? PlayerHolds.Compose( geometry, byRole ) : new PlayerHolds.Composed();
		Clip Pose( BoneTransform[] locals, string name ) => BuildPose( skeleton, geometry, locals, $"{model}/player/{name}.anim" );
		var ready = holds.Ready.ToDictionary( r => r.Key, r => Pose( r.Value, $"ready_{r.Key.Kind}_{r.Key.Stance}" ) );
		var aimed = holds.Aimed.ToDictionary( r => r.Key, r => Pose( r.Value, $"aimed_{r.Key.Kind}_{r.Key.Stance}" ) );
		var sheets = holds.Sheets.ToDictionary( s => s.Key, s => s.Value.Select( p => (Angles: new Vector2( p.Angles.X, p.Angles.Y ), Pose: Pose( p.Pose, $"sheet_{s.Key.Kind}_{s.Key.Stance}_{p.Frame}" )) ).ToList() );

		Log.Info( $"FoxEngine: player graph for {model}: {clips.Count} clips of {set.Clips.Count} ({set.Name}), holds {string.Join( ", ", holds.Kinds )}, aim sheets {string.Join( ", ", sheets.Select( s => $"{s.Key.Kind} {s.Key.Stance} {s.Value.Count}" ) )}; paces (in/s) "
			+ string.Join( ", ", new[] { PlayerRoles.Walk, PlayerRoles.Run, PlayerRoles.Dash, PlayerRoles.CrouchWalk, PlayerRoles.CrouchRun, PlayerRoles.Crawl }
				.Concat( PlayerRoles.BoxStances.SelectMany( b => b.Gaits ) ).Where( paces.ContainsKey ).Select( r => $"{r} {paces[r].Length:0}" ) ) );
		// The moves the addon carries him through itself (every clip plays in place): where the game's root goes over
		// each, ten samples "seconds:ahead/left" in inches, so the addon can move him as the feet do
		var travels = new List<string>();
		foreach ( var role in PlayerRoles.Actions )
			if ( byRole.TryGetValue( role, out var action ) && MotionLibrary.TravelText( action, 10, Npc.SoldierSettings.Metre ) is { } text )
				travels.Add( $"{role} ({action.Duration:0.00} s{( action.Looping ? ", a loop" : "" )}) {text}" );
		if ( travels.Count > 0 ) Log.Info( $"FoxEngine: player graph for {model}: root travel (in): {string.Join( "; ", travels )}" );
		if ( holds.Kinds.Count > 0 )
			Log.Info( $"FoxEngine: player graph for {model}: barrel in the right hand (x y z) {string.Join( ", ", holds.Barrels.Select( b => $"{b.Key} {b.Value.X:0.000} {b.Value.Y:0.000} {b.Value.Z:0.000}" ) )}; "
				+ $"hands short of the gun (in) {string.Join( ", ", holds.Misses.Select( m => $"{m.Key} {m.Value:0.0}" ) )}" );
		return BuildGraph( skeleton, geometry, clips, paces, holds.Kinds, ready, aimed, sheets );
	}

	/// <summary>The bone mask the kinds' ready arms are laid on with: both arms, from the shoulders down.</summary>
	internal const string ArmsMask = "arms";

	/// <summary>The player's skeleton: the soldiers' (<see cref="SoldierGraphLoader.BuildSkeleton"/>) and the arms' mask.</summary>
	static Skeleton BuildSkeleton( CharacterGeometry geometry, string path )
	{
		var builder = new SkeletonBuilder();
		for ( int i = 0; i < geometry.Bones.Count; i++ )
		{
			var bone = geometry.Bones[i];
			var parent = bone.Parent >= 0 ? geometry.Bones[bone.Parent] : null;
			var local = new Transform( parent is null ? bone.Position : bone.Position - parent.Position );
			builder.AddBone( bone.Name, local, parent?.Name );
		}
		if ( AnimationBaker.HasFacing( geometry ) ) builder.AddBone( AnimationBaker.FacingBone, AnimationBaker.Facing, null );
		if ( geometry.Bones.Count > 0 && SoldierGraphLoader.BoneIndex( geometry, SoldierGraphLoader.SpineBone ) > 0 )
			builder.AddBoneMask( SoldierGraphLoader.UpperBody, new Dictionary<string, float> { [geometry.Bones[0].Name] = 0f, [SoldierGraphLoader.SpineBone] = 1f } );
		if ( geometry.FindBone( PlayerHolds.LeftShoulder ) > 0 && geometry.FindBone( PlayerHolds.RightShoulder ) > 0 )
			builder.AddBoneMask( ArmsMask, new Dictionary<string, float>
			{
				[geometry.Bones[0].Name] = 0f, [PlayerHolds.LeftShoulder] = 1f, [PlayerHolds.RightShoulder] = 1f,
			} );
		return builder.Create( path );
	}

	/// <summary>A pose (local transforms) held: given twice so it has a length.</summary>
	static Clip BuildPose( Skeleton skeleton, CharacterGeometry geometry, BoneTransform[] locals, string path )
	{
		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = 30 };
		var transforms = new Transform[geometry.Bones.Count + ( AnimationBaker.HasFacing( geometry ) ? 1 : 0 )];
		if ( transforms.Length > locals.Length ) transforms[^1] = AnimationBaker.Facing;
		for ( int b = 0; b < locals.Length; b++ ) transforms[b] = AnimationBaker.ToEngine( locals[b] );
		builder.AddFrame( transforms );
		builder.AddFrame( transforms );
		return builder.Create( path );
	}

	Graph BuildGraph( Skeleton skeleton, CharacterGeometry geometry, Dictionary<string, Clip> clips, Dictionary<string, Vector2> paces, List<string> kinds,
		Dictionary<(string Kind, string Stance), Clip> ready, Dictionary<(string Kind, string Stance), Clip> aimed,
		Dictionary<(string Kind, string Stance), List<(Vector2 Angles, Clip Pose)>> sheets )
	{
		var builder = new GraphBuilder().WithSkeleton( skeleton );
		// Every parameter is declared before the first node: the engine refuses the graph otherwise
		var speed = builder.FloatParameter( "speed", 0, 1000 );
		var moving = builder.BoolParameter( "moving" );
		var moveX = builder.FloatParameter( "move_x", -1000, 1000 );
		var moveY = builder.FloatParameter( "move_y", -1000, 1000 );
		var stance = builder.IdParameter( "stance", Stances );
		var armed = builder.BoolParameter( "armed" );
		// (the kinds this body's set has holds for, the rifle first: the addon reads them)
		var weapon = builder.IdParameter( "weapon", kinds.Count > 0 ? kinds.ToArray() : new[] { PlayerHolds.Rifle } );
		var aimYaw = builder.FloatParameter( "aim_yaw", -180, 180 );
		var aimPitch = builder.FloatParameter( "aim_pitch", -90, 90 );
		var aim = builder.FloatParameter( "aim", 0, 1 );
		var lookPitch = builder.FloatParameter( "look_pitch", -90, 90 );
		var lookYaw = builder.FloatParameter( "look_yaw", -180, 180 );
		var look = builder.FloatParameter( "look", 0, 1 );
		var actions = PlayerRoles.Actions.Where( clips.ContainsKey ).ToArray();
		var action = builder.IdParameter( "action", new[] { "none" }.Concat( actions ).ToArray() );
		var acting = builder.BoolParameter( "acting" );
		// Sitting: the seats this set has a loop for, and the pace of the machine under him
		var seatKinds = PlayerRoles.Seats.Where( k => k.Loops.Any( l => clips.ContainsKey( l.Loop ) ) ).ToArray();
		var seat = builder.IdParameter( "seat", new[] { "none" }.Concat( seatKinds.Select( k => k.Seat ) ).ToArray() );
		var seatGait = builder.IdParameter( "seat_gait", PlayerRoles.SeatGaits );
		// Items: those this set has their loops for
		var boxStances = PlayerRoles.BoxStances.Where( b => clips.ContainsKey( b.Idle ) ).ToArray();
		var cigarStances = PlayerRoles.CigarStances.Where( c => clips.ContainsKey( c.Idle ) ).ToArray();
		var itemKinds = new List<string>();
		if ( boxStances.Length > 0 ) itemKinds.Add( PlayerRoles.ItemBox );
		if ( cigarStances.Length > 0 ) itemKinds.Add( PlayerRoles.ItemCigar );
		var item = builder.IdParameter( "item", new[] { "none" }.Concat( itemKinds ).ToArray() );

		GraphBuilder.Node Loop( params string[] roles )
		{
			var clip = roles.Select( r => clips.GetValueOrDefault( r ) ).FirstOrDefault( c => c is not null ) ?? clips[PlayerRoles.Idle];
			return builder.Clip( clip, new() { Looping = true, SampleRootMotion = false } );
		}
		float Pace( string role, float fallback ) => paces.TryGetValue( role, out var v ) ? v.Length : fallback;

		var ease = GraphBuilder.Easing.InOutSine;
		var step = new GraphBuilder.TransitionSettings { Duration = 0.3f, BlendEasing = ease };
		var stopped = builder.Not( moving );
		// Each kind by "weapon"; anything else (unset included) is the rifle
		var isKind = new Dictionary<string, GraphBuilder.Node>();
		foreach ( var k in kinds.Where( k => k != PlayerHolds.Rifle ) ) isKind[k] = builder.IdCompare( weapon, k );
		isKind[PlayerHolds.Rifle] = isKind.Count > 0 ? builder.Not( isKind.Values.Aggregate( ( a, b ) => builder.Or( a, b ) ) ) : builder.Constant( true );
		GraphBuilder.Node Held( Clip pose ) => builder.Clip( pose, new() { Looping = true, SampleRootMotion = false } );

		// A node per kind (those <paramref name="make"/> gives one for; a kind it gives none plays the rifle's), by "weapon",
		// with a soft fade between; null when there is none at all
		GraphBuilder.Node ByKind( Func<string, GraphBuilder.Node> make )
		{
			var nodes = new List<(string Kind, GraphBuilder.Node Node)>();
			foreach ( var k in kinds )
				if ( make( k ) is { } node ) nodes.Add( (k, node) );
			if ( nodes.Count == 0 ) return null;
			if ( nodes.Count == 1 ) return nodes[0].Node;
			// The rifle's stands in for those with none (the first given when the rifle has none)
			var fallback = nodes.FirstOrDefault( n => n.Kind == PlayerHolds.Rifle );
			if ( fallback.Node is null ) fallback = nodes[0];
			var machine = builder.StateMachine();
			var states = new List<(GraphBuilder.Node When, GraphBuilder.StateMachineBuilder.State State)>();
			var others = nodes.Where( n => n.Kind != fallback.Kind ).Select( n => (When: isKind[n.Kind], n.Node) ).ToList();
			var fallbackWhen = builder.Not( others.Select( o => o.When ).Aggregate( ( a, b ) => builder.Or( a, b ) ) );
			states.Add( (fallbackWhen, machine.AddState( fallback.Node )) );
			foreach ( var (when, node) in others )
			{
				var state = machine.AddState( node );
				machine.SetEntryCondition( state, when );
				states.Add( (when, state) );
			}
			foreach ( var (_, from) in states )
				foreach ( var (when, to) in states )
					if ( from != to ) machine.AddTransition( from, to, when, step );
			return machine;
		}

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

		// A sheet's held frames on a 2D blend over where the target is (aim_yaw, aim_pitch)
		GraphBuilder.Node Sheet( List<(Vector2 Angles, Clip Pose)> poses )
		{
			var space = builder.BlendSpace2D( aimYaw, aimPitch );
			foreach ( var (angles, pose) in poses ) space.Add( angles, Held( pose ) );
			return space;
		}

		// The ready moves in their eight directions, each at its measured velocity (forward, left); none that travel: the
		// gaits. Standing and crouched, still and moving, the kind's arms over them (the ready idles and moves are an
		// empty-handed guard: the game lays each weapon's arms over them). Prone, lying still, the kind's ready pose, aiming
		// blending it into its prone sheet (or its one aiming pose) by "aim" (the sheet turns his whole body, onto his side
		// and back, so it plays here, in the stance's own state, only once the game's move into prone is done); crawling,
		// the ready crawl carries the gun
		GraphBuilder.Node Ready( string stanceName, string still, Func<GraphBuilder.Node> unarmedMoving, params string[] families )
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
			GraphBuilder.Node ProneStill( string k )
			{
				var rest = ready.TryGetValue( (k, "prone"), out var pose ) ? Held( pose ) : Loop( still );
				if ( sheets.GetValueOrDefault( (k, "prone") ) is { } poses ) return builder.Blend( rest, Sheet( poses ), aim );
				if ( aimed.TryGetValue( (k, "prone"), out var aimPose ) ) return builder.Blend( rest, Held( aimPose ), aim );
				return rest;
			}
			GraphBuilder.Node Going()
			{
				if ( points.Count < 3 ) return unarmedMoving();
				var space = builder.BlendSpace2D( moveX, moveY );
				foreach ( var (at, role) in points ) space.Add( at, Loop( role ) );
				return space;
			}
			if ( stanceName == "prone" ) return Moves( ByKind( ProneStill ) ?? Loop( still ), Going() );
			var moves = Moves( Loop( still ), Going() );
			if ( skeleton.MaskCount < 2 || ByKind( k => ready.TryGetValue( (k, stanceName), out var pose ) ? Held( pose ) : null ) is not { } arms ) return moves;
			return builder.Layers( moves ).AddLayer( arms, new()
			{
				Weight = builder.Constant( 1f ), BoneMask = builder.BoneMask( ArmsMask ), BlendMode = GraphBuilder.LayerBlendMode.Overlay, IgnoreEvents = true,
			} );
		}

		// (made afresh for each use: a node has one parent)
		GraphBuilder.Node StandGaits() => Gaits( (PlayerRoles.Walk, WalkFallback), (PlayerRoles.Run, RunFallback), (PlayerRoles.Dash, DashFallback) );
		GraphBuilder.Node CrouchGaits() => Gaits( (PlayerRoles.CrouchWalk, CrouchWalkFallback), (PlayerRoles.CrouchRun, CrouchRunFallback) );
		GraphBuilder.Node ProneGaits() => Gaits( (PlayerRoles.Crawl, CrawlFallback) );

		var notArmed = builder.Not( armed );
		var inStance = Stances.ToDictionary( s => s, s => builder.IdCompare( stance, s ) );
		var across = new GraphBuilder.TransitionSettings { Duration = 0.4f, BlendEasing = ease };
		var into = new GraphBuilder.TransitionSettings { Duration = 0.2f, BlendEasing = ease };

		// A state per stance (and, with byArms, per armed or not), the game's moves between stances played standing still
		GraphBuilder.Node StanceMachine( Dictionary<(string Stance, bool Armed), GraphBuilder.Node> nodes, Dictionary<(string From, string To), string> moves, bool byArms )
		{
			var machine = builder.StateMachine();
			var states = nodes.ToDictionary( n => n.Key, n => machine.AddState( n.Value ) );
			GraphBuilder.Node Wanted( string s, bool withWeapon ) => byArms ? builder.And( inStance[s], withWeapon ? armed : notArmed ) : inStance[s];
			// A graph made while he is already crouched, prone or armed (a late joiner's view of him) starts there, not standing
			foreach ( var ((s, withWeapon), state) in states ) machine.SetEntryCondition( state, Wanted( s, withWeapon ) );

			var between = new Dictionary<(string From, string To), GraphBuilder.StateMachineBuilder.State>();
			foreach ( var ((from, to), role) in moves )
				if ( clips.TryGetValue( role, out var clip ) && states.Keys.Any( k => k.Stance == from ) && states.Keys.Any( k => k.Stance == to ) )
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
				foreach ( var ((s, withWeapon), state) in states )
				{
					if ( s == toStance )
					{
						machine.AddTransition( move, state, builder.And( Wanted( s, withWeapon ), moving ), across );
						machine.AddTransition( move, state, builder.And( Wanted( s, withWeapon ), machine.Completed( move, 0.2f ) ), into );
					}
					else machine.AddTransition( move, state, Wanted( s, withWeapon ), across );
				}
			}
			return machine;
		}

		// One state per stance, unarmed and armed
		var afootStates = new Dictionary<(string Stance, bool Armed), GraphBuilder.Node>
		{
			[("stand", false)] = Moves( Loop( PlayerRoles.Idle ), StandGaits() ),
			[("stand", true)] = Ready( "stand", PlayerRoles.ReadyIdle, StandGaits, PlayerRoles.ReadyWalk, PlayerRoles.ReadyRun ),
			[("crouch", false)] = Moves( Loop( PlayerRoles.CrouchIdle ), CrouchGaits() ),
			[("crouch", true)] = Ready( "crouch", PlayerRoles.CrouchReadyIdle, CrouchGaits, PlayerRoles.CrouchReadyWalk, PlayerRoles.CrouchReadyRun ),
			[("prone", false)] = Moves( Loop( PlayerRoles.ProneIdle, PlayerRoles.CrouchIdle ), ProneGaits() ),
			[("prone", true)] = Ready( "prone", PlayerRoles.ProneReadyIdle, ProneGaits, PlayerRoles.ProneReadyCrawl ),
		};
		// The game's moves between stances, played standing still
		var afootMoves = new Dictionary<(string From, string To), string>
		{
			[("stand", "crouch")] = PlayerRoles.StandToCrouch, [("crouch", "stand")] = PlayerRoles.CrouchToStand,
			[("crouch", "prone")] = PlayerRoles.CrouchToProne, [("prone", "crouch")] = PlayerRoles.ProneToCrouch,
			[("stand", "prone")] = PlayerRoles.StandToProne, [("prone", "stand")] = PlayerRoles.ProneToStand,
		};
		var machine = StanceMachine( afootStates, afootMoves, true );

		GraphBuilder.Node output = machine;

		// Items, over the stance machine while "item" names one (the seat over them; the aim, the head and the actions
		// still over both): in the box, its own stance machine (its loops still and moving by stance, its gaits blended by
		// speed as his own, the game's moves between its stances; armed or not alike); with the cigar, standing or
		// crouched, the stance's lighting, then its loop, and once "item" is none again, standing still, the move putting
		// it away, then the stance machine (moving off, then or during it: straight there). Prone with the cigar, the
		// stance machine plays
		if ( itemKinds.Count > 0 )
		{
			var top = builder.StateMachine();
			var afoot = top.AddState( output );
			var change = new GraphBuilder.TransitionSettings { Duration = 0.3f, BlendEasing = ease };
			var withBox = builder.IdCompare( item, PlayerRoles.ItemBox );
			var withCigar = builder.IdCompare( item, PlayerRoles.ItemCigar );
			GraphBuilder.StateMachineBuilder.State boxed = null;
			if ( boxStances.Length > 0 )
			{
				var boxNodes = boxStances.ToDictionary( b => (b.Stance, false), b => Moves( Loop( b.Idle ),
					Gaits( b.Gaits.Select( g => (g, BoxFallback( g )) ).ToArray() ) ) );
				var boxMoves = new Dictionary<(string From, string To), string>
				{
					[("stand", "crouch")] = PlayerRoles.BoxStandToCrouch, [("crouch", "stand")] = PlayerRoles.BoxCrouchToStand,
					[("crouch", "prone")] = PlayerRoles.BoxCrouchToProne, [("prone", "crouch")] = PlayerRoles.BoxProneToCrouch,
				};
				boxed = top.AddState( StanceMachine( boxNodes, boxMoves, false ) );
				top.SetEntryCondition( boxed, withBox );
				top.AddTransition( afoot, boxed, withBox, change );
				top.AddTransition( boxed, afoot, builder.Not( withBox ), change );
			}
			if ( cigarStances.Length > 0 )
			{
				var smokingIn = cigarStances.ToDictionary( c => c.Stance, c => builder.And( withCigar, inStance[c.Stance] ) );
				var proneWithCigar = builder.And( withCigar, builder.Not( smokingIn.Values.Aggregate( ( x, y ) => builder.Or( x, y ) ) ) );
				var noItem = boxed is null ? builder.Not( withCigar ) : builder.Not( builder.Or( withCigar, withBox ) );
				var lit = new Dictionary<string, GraphBuilder.StateMachineBuilder.State>();
				var lighting = new Dictionary<string, GraphBuilder.StateMachineBuilder.State>();
				var ending = new Dictionary<string, GraphBuilder.StateMachineBuilder.State>();
				GraphBuilder.StateMachineBuilder.State Once( string role ) => clips.TryGetValue( role, out var clip ) ? top.AddState( builder.Clip( clip, new() { Looping = false, SampleRootMotion = false } ) ) : null;
				foreach ( var (s, start, idle, end) in cigarStances )
				{
					lit[s] = top.AddState( Loop( idle ) );
					// (a graph made while he smokes starts on the loop)
					top.SetEntryCondition( lit[s], smokingIn[s] );
					if ( Once( start ) is { } lighted ) lighting[s] = lighted;
					if ( Once( end ) is { } ended ) ending[s] = ended;
				}
				foreach ( var (s, _, _, _) in cigarStances )
				{
					// Lit from the stance machine (the box goes there first): the lighting, then the loop
					top.AddTransition( afoot, lighting.GetValueOrDefault( s ) ?? lit[s], smokingIn[s], change );
					if ( lighting.TryGetValue( s, out var lighted ) )
					{
						top.AddTransition( lighted, lit[s], builder.And( smokingIn[s], top.Completed( lighted, 0.3f ) ), change );
						top.AddTransition( lighted, afoot, noItem, change );
					}
					// Lighting or lit: another stance's loop, the box, or prone the stance machine
					foreach ( var from in new[] { lit[s], lighting.GetValueOrDefault( s ) } )
					{
						if ( from is null ) continue;
						foreach ( var (other, _, _, _) in cigarStances )
							if ( other != s ) top.AddTransition( from, lit[other], smokingIn[other], across );
						if ( boxed is not null ) top.AddTransition( from, boxed, withBox, change );
						top.AddTransition( from, afoot, proneWithCigar, across );
					}
					// Put away standing still: the end, then the stance machine; moving off (then or during it): straight there
					if ( ending.TryGetValue( s, out var ended ) )
					{
						top.AddTransition( lit[s], ended, builder.And( noItem, stopped ), change );
						top.AddTransition( lit[s], afoot, builder.And( noItem, moving ), change );
						top.AddTransition( ended, afoot, builder.Or( moving, top.Completed( ended, 0.3f ) ), change );
						foreach ( var (other, _, _, _) in cigarStances ) top.AddTransition( ended, lit[other], smokingIn[other], change );
						if ( boxed is not null ) top.AddTransition( ended, boxed, withBox, change );
					}
					else top.AddTransition( lit[s], afoot, noItem, change );
				}
			}
			output = top;
		}

		// Seated: the seat's loop for the machine's gait (its first, at rest, for a gait it has none for), over the rest
		// of the graph while "seat" names one; the aim, the head and the actions still play over it
		GraphBuilder.Node Seated( (string Gait, string Loop)[] loops )
		{
			var present = loops.Where( l => clips.ContainsKey( l.Loop ) ).ToArray();
			if ( present.Length == 1 ) return Loop( present[0].Loop );
			var byGait = builder.StateMachine();
			var when = present.Select( l => builder.IdCompare( seatGait, l.Gait ) ).ToArray();
			var gaits = present.Select( l => byGait.AddState( Loop( l.Loop ) ) ).ToArray();
			var atRest = builder.Not( when.Skip( 1 ).Aggregate( ( a, b ) => builder.Or( a, b ) ) );
			for ( int i = 0; i < gaits.Length; i++ )
			{
				var into = i == 0 ? atRest : when[i];
				if ( i > 0 ) byGait.SetEntryCondition( gaits[i], into );
				for ( int j = 0; j < gaits.Length; j++ )
					if ( j != i ) byGait.AddTransition( gaits[j], gaits[i], into, step );
			}
			return byGait;
		}
		if ( seatKinds.Length > 0 )
		{
			var top = builder.StateMachine();
			var afoot = top.AddState( output );
			var sitting = seatKinds.Select( k => (When: builder.IdCompare( seat, k.Seat ), State: top.AddState( Seated( k.Loops ) )) ).ToList();
			var onFoot = builder.Not( sitting.Select( x => x.When ).Aggregate( ( a, b ) => builder.Or( a, b ) ) );
			var sit = new GraphBuilder.TransitionSettings { Duration = 0.35f, BlendEasing = ease };
			foreach ( var (when, state) in sitting )
			{
				top.SetEntryCondition( state, when );
				top.AddTransition( afoot, state, when, sit );
				top.AddTransition( state, afoot, onFoot, sit );
				foreach ( var (otherWhen, other) in sitting )
					if ( other != state ) top.AddTransition( state, other, otherWhen, sit );
			}
			output = top;
		}

		// Aim, standing or crouched: the kind's sheet for the stance (the throw: its one aiming pose; the shield: none) from
		// the spine up, blended in the model's space (root to tip), so the sheet's turn at the waist is kept and it holds its
		// aim over the moves below
		if ( sheets.Keys.Any( k => k.Stance != "prone" ) )
		{
			var aiming = builder.StateMachine();
			var none = aiming.AddOffState();
			var sheetStates = new List<(GraphBuilder.Node When, GraphBuilder.StateMachineBuilder.State State)>();
			foreach ( var ((k, s), poses) in sheets )
				if ( s != "prone" ) sheetStates.Add( (builder.And( inStance[s], isKind[k] ), aiming.AddState( Sheet( poses ) )) );
			foreach ( var ((k, s), pose) in aimed )
				if ( s != "prone" ) sheetStates.Add( (builder.And( inStance[s], isKind[k] ), aiming.AddState( Held( pose ) )) );
			var anySheet = sheetStates.Select( x => x.When ).Aggregate( ( a, b ) => builder.Or( a, b ) );
			foreach ( var (when, state) in sheetStates )
			{
				aiming.SetEntryCondition( state, when );
				aiming.AddTransition( none, state, when, across );
				aiming.AddTransition( state, none, builder.Not( anySheet ), across );
				foreach ( var (otherWhen, other) in sheetStates )
					if ( other != state ) aiming.AddTransition( state, other, otherWhen, across );
			}
			output = builder.Layers( output ).AddLayer( aiming, new()
			{
				Weight = aim, BoneMask = builder.BoneMask( SoldierGraphLoader.UpperBody ), BlendMode = GraphBuilder.LayerBlendMode.ModelSpaceRotationOnly, IgnoreEvents = true,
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
				// (the moves of close combat lead only into each other)
				bool combat = CqcMoves.Is( role );
				var nexts = actions.Where( next => next != role && CqcMoves.Is( next ) == combat ).ToArray();
				foreach ( var next in nexts ) layer.AddTransition( playing[role], playing[next], enter[next], chained );
				layer.AddTransition( playing[role], off, dropped[role], fadeOut );
				// A part of a hold another follows stays at its end till that one comes, as the soldier's does
				if ( CqcMoves.Find( role ) is { Held: true } or { Role: CqcMoves.Grab } || !done.TryGetValue( role, out var finished ) ) continue;
				layer.AddTransition( playing[role], finished, layer.Completed( playing[role], 0.25f ), fadeOut );
				foreach ( var next in nexts ) layer.AddTransition( finished, playing[next], enter[next], fadeIn );
				layer.AddTransition( finished, off, dropped[role], new GraphBuilder.TransitionSettings { Duration = 0.01f } );
			}
			output = builder.Layers( output ).AddLayer( layer, new() { Weight = builder.Constant( 1f ), IgnoreEvents = true } );
		}

		return builder.Create( output, Path );
	}
}
