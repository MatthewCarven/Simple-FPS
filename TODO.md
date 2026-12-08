# TODO

## Next
- [x] Matthew: play it and tune it (double-click `start.cmd`, Tab for the panel). Done 2026-11-24: it
      feels good with every default unchanged.
- [ ] Matthew: check that bobbing at a liquid's surface no longer builds speed (capped 2026-11-24). It's
      the last movement change not yet tried by hand.
- [x] Milestone 3: bake (see PLAN.md). Built 2026-11-24 as 3a, 3b and 3c; the hand checks are below.

## Milestone 3
Agreed 2026-11-24: maps and textures only, run as three sessions. 3a first, then 3b and 3c side by side
(Matthew, 2026-11-24), each in its own git worktree under `.claude/worktrees`. A worktree has no `content/`
of its own, so the game and `start.cmd` look for it and for Godot further up (06e8153).

3a, map bake:
- [x] Bake each map to our own format in `cache/`, keyed on file hash and bake version: meshes, light
      atlas, collision, entities, title and author. The game loads only the baked file. Done 2026-11-24.
- [x] Honour the `.override` entity files. Done, including the 12 that play another map's `.bsp` under
      their own name.
- [x] Spot renamed copies by hash (`q2pduel7` = `q2rdm2`), so the map list can hide them. Done: 8 found.

3b, textures:
- [x] Bake textures to our own format. Done 2026-11-24: one file per name in `cache/textures`, decoded
      and mipmapped, keyed like maps.
- [x] Swap in high-res textures from `content/q2textures-master/pak99_textures/textures`, keeping the
      `.wal` size for texture coordinates. Done: 1,331 names, leaving out 16 whose shape isn't the
      `.wal`'s (Matthew).
- [x] A switch between high-res and the original textures: a setting, plus a key while testing. Original
      textures stay smooth, as now. Done: T, saved in `user://options.json`, high-res by default.
- [x] Skies. Done: each map's own box from `content/env`, spinning where the map says. The pack's skies
      are used only where they're the original redrawn, which today is just `night1` (Matthew).
- [ ] Matthew: try T by hand, and look at a few skies, including one that spins (`revnem`, 3 degrees a
      second). Both have only been seen in pictures or run headless.

3c, map list:
- [x] A map list at start, with titles and authors from the bake and renamed copies hidden.
      `start.cmd --map=name` still skips it. Done 2026-11-24: one list sorted by title, a search box,
      Enter or double-click to play, and an Esc menu in a map (Resume, Map list, Quit). Maps without
      deathmatch spawns are hidden too.
- [x] The bake's index only lists maps baked so far. Done: Matthew chose a quick read over baking
      everything. The list reads each map's title straight from the map, about 0.2 s for all 375.
- [x] Matthew: of a set of copies, which name is kept. Done: the shortest, then the one that sorts
      first (Matthew, 2026-11-24), so `q2rdm2` stays and `q2pduel7` is hidden. The index uses the
      same rule.
- [ ] Matthew: try the map list by hand. Search, arrows, Enter, double-click, and Esc then "Map list"
      have only been run headless or by script, and the list's look only seen in one picture.

## Milestone 4
Agreed 2026-11-25. Three sessions: 4a and 4b side by side in worktrees, then 4c, which needs both.

Out of 363 maps: lifts 163, doors 159 (plus 37 swinging, 36 secret), teleporters 136, buttons 94, touch
triggers 92 (`trigger_multiple`) and 39 (`trigger_once`), trains 53, spinning things 48, timers 41, push
zones 40, relays 24, hurt zones 23, `func_wall` 65, ambient sound spots (`target_speaker`) 191.

4a, sounds:
- [x] Bake WAV sounds to our own format in `cache/sounds`, keyed like maps and textures. Done 2026-11-25:
      16-bit mono, read by our own reader.
- [x] Play sounds placed in the world, fading with distance as the map's `attenuation` says. Done: loops
      fade like the original's, whatever the keys say, and one-offs follow the keys. Both are cut off by the
      map's visibility data, as in the original (Matthew, both).
- [x] The maps' ambient sound spots (`target_speaker`): looping ones play from the start, triggered ones
      wait for 4b's triggers. Done, and Matthew heard them on `redpen`.

4b, triggers and teleporters:
- [x] The map object system in the simulation: names and targets, touch triggers (`trigger_multiple`,
      `trigger_once`), `trigger_relay`, `trigger_counter`, `trigger_always`, `func_timer`, delays. Done
      2026-11-25, with killtargets and map messages on screen (Matthew).
- [x] Teleporters (`misc_teleporter` to `misc_teleporter_dest`): keep speed, turned to face the exit
      (Matthew). Our own glowing pad with a soft light (Matthew). Done, with a dim disc at each exit
      (Matthew). Matthew went through them on `q2pduel1` and said they work well.
- [x] Push zones (`trigger_push`), keeping the map's speed and direction. Done, and tried by hand on
      `q2pduel1`.
- [x] Hurt zones (`trigger_hurt`) found and marked, ready for damage in milestone 5. Done.
- [ ] Matthew: is the teleporter pad's light bright enough, and the exit disc dim enough? Neither was
      commented on. Both are constants at the top of `TeleporterPads.cs`.
- [x] Push zones reworked by hand (Matthew, 2026-11-25): they take hold of you only on their own floor or
      while you rise, and jump pads keep your speed while you hold a movement key. A panel switch brings back
      the original's.
- [ ] Matthew: walk off `q2pduel1`'s upper ledge standing up, into the jump pad's shaft. Only the crouched
      drop has been tried by hand.
- [ ] Sideways wind and carry zones no longer push you while you fall through them. Watch for a map that
      needed it; `q2e3m5`'s chains of pushes are the likeliest.

4c, moving things (after 4a and 4b), built 2026-11-26:
- [x] Doors (`func_door`, `func_door_rotating`, `func_door_secret`), lifts (`func_plat`), trains
      (`func_train` with `path_corner`), spinning things (`func_rotating`), buttons (`func_button`),
      `func_wall` and `func_water`. Done.
- [x] Players collide with them, ride them, and get pushed by them. A blocked door or lift backs off
      until damage exists. Done: trains, spinning things, crusher doors and doors that never close wait
      for you instead (Matthew).
- [x] Jumping off a moving lift or train keeps its speed (Matthew). Done: all of it, whichever way you
      leave, and landing on one takes its flat speed off yours (Matthew).
- [x] Their sounds, from 4a. Also the teleporter's, at both ends, and the push zone's wind. Done, plus
      the teleporter pad's hum, as in the original.
- [x] Trigger sounds. Done: a trigger's `sounds` plays with its message, and every other message plays
      the talk sound, as in the original. No trigger in the maps has a `noise` key.
- [x] Closed doors cut sounds off, as in the original. Done, through the map's areas and
      `func_areaportal`.
- [x] Triggered speakers. Done: Matthew chose the original's for-ever loop for a one-off with a cue
      point. It affects 4 speakers in 3 maps (`risc1`, `q2start`, `refuge`).
- [x] Matthew: try doors, a lift, a train and a button by hand. Done 2026-11-26: lifts, doors and the
      train on `rene09` work, and jumping in place on the train lands you back on it; buttons work on
      `redpen`, and a named door shows its message when pressed against.
- [ ] Matthew: still to try by hand: a lift launch (jump while a lift rises, on `rene09`), walking off
      the moving train, the swinging door and closed doors cutting sound off (both on `redpen`), and
      whether the view stays smooth while riding. No sounds have been commented on yet.
- [ ] Not built, listed in each map's log: `func_plat2` (5, a later game's lift), `func_conveyor` (1),
      `func_object` (2) and `trigger_elevator` (4 maps). `func_explosive` (63) waits for milestone 5.
- [ ] My calls from memory of how the original behaved, worth a look if something feels off: sliding
      doors go twice their `speed` (the original's deathmatch rule); a button with no `wait` comes back
      after 3 seconds (its notes said 1); a lift's `accel` of 500 means almost at once; a train stopped at
      a corner that waits for ever carries on when used again, where the original's stayed put unless it
      had flag 2; a use aimed at the second door of a team works the whole team, where the original
      ignored it.

## Milestone 5
Agreed 2026-12-06, widened 2026-12-07 (Matthew: a gun for every one of the maps' nine weapon spots, and more
sessions is fine). Four sessions: 5a first, then 5b and 5c side by side in worktrees, then 5d.

Out of the 354 deathmatch maps, by maps: weapon spots are rocket launcher 311, railgun 290, super shotgun 282,
chaingun 281, grenade launcher 271, machinegun 255, hyperblaster 185, shotgun 167 and BFG 89. Ammo: rockets
302, bullets 298, shells 297, slugs 277, grenades 267, cells 219. Health: large 263, mega 225, normal 218,
small 156. Armour: combat 240, shards 187, body 173, jacket 155. 5 maps have no weapon spots, and 34 have
only one kind.

The ten guns. Names are working names, ours to change. Each is written from how that kind of gun plays, not
from another game's code, and its numbers are tuned by hand on the panel.

| Gun | Map spot | Ammo | How it plays | Built in |
|---|---|---|---|---|
| Sidearm | none, you spawn with it | endless | A slow glowing bolt. Weak. | 5b |
| Shotgun | `weapon_shotgun` | shells | Instant hit, a tight cluster of pellets. | 5a |
| Double shotgun | `weapon_supershotgun` | shells, two a shot | Instant hit, a wide spread, one hard kick. | 5a |
| Machine gun | `weapon_machinegun` | bullets | Instant hit, rapid, steady recoil. | 5a |
| Chaingun | `weapon_chaingun` | bullets | Instant hit, spins up to a very fast rate and eats ammo. | 5a |
| Slug gun | `weapon_railgun` | slugs | Instant hit that passes through people. Slow to fire, hits and kicks hard. | 5a |
| Grenade launcher | `weapon_grenadelauncher` | grenades | Lobbed grenades that bounce, and go off on a timer or on hitting someone. | 5b |
| Rocket launcher | `weapon_rocketlauncher` | rockets | A straight-flying rocket with a blast. | 5b |
| Pulse gun | `weapon_hyperblaster` | cells | A rapid stream of glowing bolts. | 5b |
| Big blast | `weapon_bfg` | cells, many a shot | A slow, huge glowing ball with a wide blast that also hurts whoever can see it go off. | 5b |

5a, health and the instant-hit guns:
- [x] Health, damage, dying and respawning, all judged in the simulation. Done 2026-12-07 (step 1): the
      view drops and goes red, and a click or jump brings you back after a second (Matthew).
- [x] Stand-in players (Matthew): idle players at other spawn spots, with health. Hits and blasts knock them
      about, and they die and respawn. They're ordinary players with no input, so bots can take them over at
      milestone 6. Drawn as a plain shape until models arrive. Done (step 1): 4 at the nearest free spots, a
      slider to 8, back by themselves after 3 seconds, and bodies are solid to each other (Matthew).
- [x] Guns as data files. All ten are declared here with their six kinds of ammo, so 5b and 5c share one
      list. Built here: shotgun, double shotgun, machine gun, chaingun and slug gun. Done: the file (step 2,
      `SimpleFps.Core/Weapons/arsenal.json`), the shotgun (step 2) and the other four (step 3).
- [x] Recoil pushes the shooter and hits push the target. Replaces the test gun on left mouse. Done (step 2):
      recoil goes straight back along your aim, so shooting down mid-air lifts you (Matthew).
- [x] Ammo for every gun but the sidearm, which never runs out (Matthew). Until 5c's pickups you spawn
      holding every gun built so far, with ammo, and a panel switch gives endless ammo for testing. Done
      (step 2): you spawn with each kind at its starting amount (the most you can carry), and running dry
      clicks and brings up the next gun with ammo.
- [x] Switching guns: number keys and the mouse wheel. Done (step 2): a change waits for the last shot to
      recover, then the gun takes a quarter second to come up, greyed on the HUD (Matthew). Wheel up goes
      up the number keys.
- [x] Long shots walk the map's tree along the line (moved from Later), and hit moving things and players.
      The current search uses a box around the whole trace, which is slow across a big map. Done (step 3):
      `BspCollision.TraceLine`, the same answers as the box search on every map, about 18 times faster.
      Doors, lifts and trains are hit where they are that tick.
- [x] What a shot looks like: tracers, hit marks, the slug's trail, and a small light at the muzzle. Done
      (step 4): a streak for each bullet, none for pellets (Matthew), the slug's straight beam, a puff where
      every shot lands (red on a body), a mark on the wall that fades after 12 seconds, and a brief light
      with no shadow. Not seen by anyone yet.
- [x] A plain HUD: health, armour, ammo and a crosshair. Health, armour and the crosshair done (step 1);
      the gun and its ammo at the bottom right (step 2).
- [x] Sounds for firing, hits, pain and death, from `content/sound` as placeholders. Done: pain and death
      (step 1); each gun's shot, the chaingun's whir up and down, a strike sound where a shot meets a wall,
      the empty click, and a tick only you hear when your shot hits (Matthew, with a panel switch) (step 4).
      Not heard by anyone yet.
- [x] Panel settings whose starting values are my call, not asked: fall damage is off, and each gun's
      damage, kick and push. Fall damage done (step 1). Each built gun's damage, kick and push done (step 2),
      plus pellets, spread and shots a second, saved to `user://guns.json` apart from the defaults.
- [x] Matthew: tune by hand, including how fast recoil alone can take you (PLAN.md, open items). Done
      2026-12-07: he tried all five guns with their sounds and effects and kept every default ("the defaults
      were great"), with recoil's top speed at 700.
- [ ] Matthew: look at step 1 by hand: the stand-ins' blocks, bumping into them, the HUD, and dying (turn on
      fall damage and drop off something tall). The block and the HUD seen on rene09. Bumping seen
      2026-12-07: dead centre stops you, off-centre slides you round, and a second push takes you through,
      which he likes and is kept. Dying from a fall not yet.
- [x] Steps 2 to 4 of 5a (WORKLOG, 2026-12-07): the gun data and shotgun, then the other four guns and shots
      along the map's tree, then sounds, effects and the damage numbers. Step 2 done 2026-12-07, with the
      damage numbers (one a shot, Matthew, and a panel switch to hide them). Steps 3 and 4 done 2026-12-07.
- [x] Matthew: try step 2 by hand: the shotgun at a stand-in (the number, the shove, the kick), the HUD's
      gun and ammo, changing guns, running dry (untick endless ammo and fire 100 shells), and the panel's
      Shotgun rows. Seen on rene09 2026-12-07: the shotgun kills a stand-in, the damage numbers look right
      and the shove feels good. Changing guns and running dry came up in step 3's run, and he kept every
      number after step 4's.
- [x] Matthew: try step 3 by hand: the double shotgun (3), machine gun (4), chaingun (5, spinning up while
      held) and slug gun (9, through a line of stand-ins). Done 2026-12-07: all work and feel good; he didn't
      find the machine gun, most likely because the chaingun had used up the bullets they share.
- [x] Say why a gun can't be picked. Done (step 4): a number key for a carried gun with no ammo clicks and the
      HUD says "Machine gun: no bullets"; the wheel still passes over it (Matthew).
- [x] The panel's sliders moved when the wheel scrolled over them, nudging four of Matthew's gun numbers. Done
      (step 4): the wheel only scrolls the panel, and the four are back at their defaults.
- [x] `user://guns.json` saves every number of every gun, so once saved it hides any later change to
      `arsenal.json`'s defaults. Save only what differs from the defaults, or say so on the panel. Done at 5b
      step 1: only numbers moved from their defaults are saved, and Matthew's file (all defaults) was trimmed.
- [x] Tune how much the rapid guns' kick adds to a backwards hop: the machine gun and chaingun add about 250
      a second, reaching the 700 top speed in under 4 seconds, against the shotgun's 8 (step 4, by hand).
      Kept as it is (Matthew, 2026-12-07).

5b, flying rounds and blasts (after 5a, beside 5c). Planned 2026-12-07 (WORKLOG): three steps, 1 flying rounds,
the rocket launcher and blasts, 2 sidearm, pulse gun and grenade launcher, 3 big blast and Matthew's tuning.
Done 2026-12-08 on the branch `claude/5b-rounds-25d0b9`, and merged into master beside 5c the same day.
- [x] Sidearm, pulse gun, grenade launcher, rocket launcher and big blast. Rocket launcher done (step 1); the
      sidearm, pulse gun and grenade launcher (step 2); the big blast (step 3). The sidearm is the gun in your hand
      at spawn. All ten guns are now built.
- [x] Rounds fly inside the simulation and hit the world, moving things and players. Grenades bounce. Done:
      rockets and bolts (steps 1 and 2) stop at walls, doors, lifts, trains and bodies, pass through their shooter
      and vanish into the sky. Grenades (step 2) bounce, roll to rest, ride lifts, go off when crushed, on their
      2.5 second fuse, or on touching anyone living but their shooter, and pass through their shooter and the dead.
- [x] Blasts shove and hurt everyone in reach, less with distance, the shooter included. Your own blasts hurt
      you at half strength and shove you fully (Matthew, 2026-12-07, both panel settings). Blast jumping is a
      wanted trick. Done (step 1): walls and closed doors shelter you, and a jump with a rocket at your feet rises
      about 297 units for 35 health.
- [x] Moving lights on energy rounds, rockets and explosions: small, no shadows. Done for every gun (steps 1 to
      3), from each gun's `roundLight` and `blastLight` in `arsenal.json`.
- [x] Their sounds, from `content/sound` as placeholders. Done for every gun (steps 1 to 3).
- [x] Matthew: try step 1 by hand. He tried it on `rene09` on 2026-12-07 and said it was good.
- [x] Matthew: try step 2 by hand. He tried it on `rene09` on 2026-12-07; the one change he wanted was the
      pulse gun's bolts yellow, tinted green, instead of violet. Done the same day.
- [x] Matthew: try step 3 by hand. He tried it on `rene09` on 2026-12-08, using up all his ammo on close-up
      shots, and said it was all good.
- [x] Matthew: tune by hand, and try a blast jump. His numbers then become the defaults in `arsenal.json`.
      Done 2026-12-08: he kept every starting number as it was, so `arsenal.json` is unchanged and the self-blast
      shares stay half hurt and full shove. He said step 1 was good, but nobody recorded whether he tried a blast
      jump in particular.
- [ ] Note for armour (5c, or whoever builds it): a direct hit from the big blast (200) should be lived through
      only at 199 health with full armour and power armour together, and even then you walk away badly hurt
      (Matthew, 2026-12-07). Power armour isn't planned anywhere yet; power-ups wait.

5c, pickups (after 5a, beside 5b), built 2026-12-07 in `claude/5c-pickups-d60291`, merged into master beside 5b
on 2026-12-08:
- [x] The maps' weapon, ammo, health and armour spots, drawn as our own glowing, colour-coded shapes
      (Matthew), with pickup and respawn sounds. They come back after a while. Done (steps 1 and 2): guns
      spinning diamonds in their ammo's colour, ammo boxes, green crosses and silver hexagon plates sized by
      amount, all bobbing with a soft glow, and a faint outline while away. Back after 30 s (guns, ammo,
      health) or 20 s (armour; big health once its extra has drained). A HUD line and an edge flash in the
      pickup's colour. Every time and amount is on the panel, saved to `user://pickups.json`.
- [x] Each of the nine common weapon spots hands out its own gun, and each ammo spot feeds the guns that use
      it (the table above). Done: a spot whose gun isn't built yet stays empty and is listed as not handled,
      and lights up once its gun is ready. A gun you carry gives its ammo, or stays if you're full (Matthew).
- [x] You spawn with only the sidearm, and carry every gun you pick up. Done: with 5b merged it's the sidearm;
      until then the shotgun stood in, with 10 shells. A new gun comes up at once only from the sidearm (Matthew). The
      panel's "Spawn with every gun" switch spawns you as 5a did, for testing.
- [x] Armour soaks part of each hit until it's used up. Done: one kind of armour, up to 200, soaking
      two-thirds of every hit but falls (Matthew). Small and big health go over 100 to 200, draining a point
      a second.
- [x] The keys pickups carry: `team` (one of a group appears), `targetname` (appears when triggered) and
      `spawnflags`. Done: teams take turns among the kinds we build; flag 1 appears when triggered (with no
      name it never does, and is reported); flag 2 is shown but can't be taken; `target` fires on pickup;
      `count` sets an ammo spot's amount.
- [x] Rare spots from other games' add-ons (21 weapon kinds, each in 3 maps or fewer, plus their ammo and
      items) are listed in each map's log, not built. Done: under "not handled yet", with power-ups.
- [ ] Grenades thrown by hand are left out for now: grenade pickups only feed the launcher. Matthew is
      happy for them to come later (2026-12-07, see Milestone 8).
- [x] Matthew: try by hand and tune respawn times, amounts and armour. Done 2026-12-07 on `q264_1`: "All
      feels great", every default kept.
- [ ] Feel armour soak in play: nothing shoots you yet, so only the tests have seen it. 5b's blasts (your
      own, at half strength) or bots will show it. Both are on master since 2026-12-08, so your own blasts
      can show it now.
- [ ] `user://pickups.json` saves every number, as `user://guns.json` does, so once saved it hides later
      changes to the built-in defaults (the item above, under 5a).

5d, map things that need damage (after 5b, for its blasts):
- [ ] Buttons you shoot (`health` key), doors that open to a shot, and secret doors with no name. 4c lists
      what waits: 88 buttons, 207 doors and most secret doors.
- [ ] Walls that break (`func_explosive`, 63 across all maps) and exploding barrels (`misc_explobox`, 14 in 5
      deathmatch maps).
- [ ] Crushing (`dmg` key): the trains, spinning things and doors that wait for you now hurt while they press.
      Doors and lifts (Matthew, 2026-12-07): one moving on its own keeps backing off, as now, but one a player
      set going (pressed its button, or walked into its trigger) crushes whoever blocks it, and the kill is
      that player's. The original crushed everyone; he prefers backing off as the rule, as more like real
      doors, which hurt you only when someone else makes them. Only partly in its way, only part of the
      damage (Matthew): it scales with how much of your body it presses on.
- [ ] Hurt zones (kept by 4b in `MapObjects.HurtZones`, with their damage and flags), lava and slime.
- [ ] Telefrags: arriving through a teleporter onto someone. A `func_wall` that appears on someone kills
      them, as the original's did; for now movement pushes them out.
- [ ] If time allows: `target_laser` (89 in 15 maps), `target_blaster` (101 in 13) and `target_explosion`
      (28 in 6).

## Milestone 6
- [ ] Bake MD2 models (moved from milestone 3).
- [ ] Dropping your gun when you die, for others to pick up (Matthew, 2026-12-07: waits for bots).
- [ ] Bot paths need to know about lifts, doors and trains, and that a lift only carries you up.

## Milestone 7
- [ ] The server owns the movement settings and sends them to each player on joining. Only the host,
      or admins they name, can change them.
- [ ] Announce a change to everyone at once, and apply it at the next round.
- [ ] Draw the announcement's picture by running a jump with the old and new settings and drawing both
      arcs, with the old and new values under it.
- [ ] Mark servers with changed movement in the server list: a badge and a one-line summary.

## Milestone 8
- [ ] Grenades thrown by hand (Matthew, 2026-12-07). Left out of milestone 5. Destruction mode needs them
      for a cataclysm device he has in mind. They can come any time after milestone 5 if wanted sooner.

## Later
- [ ] A volume setting in the options menu. Fixed at 0.7, the original's default, in `WorldSounds.cs`.
- [ ] 16 sounds the maps name are missing from `content/sound` (WORKLOG, 4a).
- [ ] An options menu with invert Y (Matthew plays inverted) and mouse speed. These belong to each
      player, so they stay out of `MoveSettings`, which the server will own. Mouse speed is fixed at
      0.1 degrees a pixel in `LocalPlayer.cs` until then.
- [ ] Moving water and lava, flowing surfaces, flickering lights and animated textures. Buttons and some
      doors and walls flip to their texture's next frames when used (flags 8 and 16, `ANIMATED`).
- [ ] 33 maps are missing at least one texture. Most missing names are `gothic_*`, so check whether
      those maps came from another game's texture set.
- [ ] Push zones aimed at a target, a feature of a later game (`q2dm1_mcp`'s two). They push along their
      angle for now, as the original did. It's an edit of an original level, so low priority.
- [ ] Power-ups wait (my call at milestone 5's planning, not asked). By deathmatch maps: quad 158,
      backpack 101, adrenaline 74, silencer 40, invulnerability 39, power shield 37, bandolier 30. Each
      map's log lists them until then.
- [ ] A gun on screen. Left out at milestone 5 (Matthew): the only models to hand aren't ours.
- [ ] Tuning by vote, once online play is stable (Matthew, 2026-12-07): each player sets the panel as they'd
      like it, and everyone can see the average of the votes already made. Not before the netcode settles.
      What it's for (Matthew, 2026-12-08): players getting beaten over the head with one gun can vote it down,
      so an overpowered player or weapon gets tuned back and the game stays fair. Every gun number is already
      a panel row (5a and 5b), so the vote has something to work on.
- [ ] Unzip or read `textures/1492.zip` and `textures/alk09.zip`.
- [ ] Decide what to do with the stray files: `.pk`, `.sfk`, `.old`, `.bad`, `.tmp`.
- [ ] Map bakes aren't compressed: 639 MB if every map is baked, against 389 MB of `.bsp` files. Compress
      them if disk space starts to matter, at some cost in load time (a bake loads in about 22 ms now).
      Texture bakes aren't either: 239 MB of originals and 903 MB of high-res if every map's are baked.
- [ ] A per-map file that overrides any texture (PLAN.md, Textures). Not built at 3b.
- [ ] Building a map's meshes is now the biggest part of loading one: about 50 ms of `ringbase`'s 120.
- [ ] 7 maps name a sky with no pictures and show a flat colour: `bonechill512_` (`q2_q3dm1` and its two
      betas), `pbsky3` (`q2dm1_mcp`), `q3dm7`, `nuke2` (`railpit`) and `unit1` (`return_dm1`).
- [ ] Damaged content, worked round for now: `env/london/*.tga` and `env/mountainlakes*.tga` (their
      `.pcx` copies are used), 66 `.pcx` sky files with no palette (unused while their `.tga` reads), and
      `textures/blue1.wal` and `textures/e2u3/green0_1.wal` (drawn as the stand-in).
