# Worklog

## 2026-11-06: planning

Planned the game with Matthew over three rounds of questions. Decisions are in PLAN.md.

Read every `.bsp` header and entity lump in `maps/` while content was still being copied in.
Matthew expected a mix of games, but it's 363 Quake 2 (IBSP 38) and one Quake 1 (`rene40q1.bsp`).
`q3dm7.bsp` is a Quake 2 format map by Gokart despite its name, so names can't be trusted and the
header is what counts.

Eight maps carry the titles of the original Quake 2 levels (`q2dm1` to `q2dm8`), and `maps/` holds many
edits of The Edge as well. Those stay out of the test and tuning set.

The texture check isn't meaningful yet. On the first pass `textures/` was flat and only 5% of references
resolved. 265 subfolders appeared after that, so the copy was still running. 512 bare texture names are
shared by more than one folder (`e2u1/metal37_2` and `e2u2/metal37_2`), so the folder structure has to be
kept. Matching on bare names would pick the wrong one.

No palette for `.wal` files found yet.

## 2026-11-06: milestone 0, setup

Matthew ran `git init` and made the GitHub repo. Added the Core, Tests and Godot projects, laid out
like Overburden: net8.0, Godot.NET.Sdk 4.7.1, Debug with the JIT optimising, and the Godot project in
its own subfolder so it never tries to import the content.

Checked: the solution builds with no warnings, 7 tests pass, and headless Godot imports and passes
`--smoke-test`. `start.cmd --smoke-test` passes too, so the folder name's `=` and spaces are fine. That
windowed run reported Forward+ on the RTX 3070 Laptop GPU.

The only real code so far is `BspFormat`, which reads a map's type from its header. It's there to prove
Core, Tests and Game connect, and milestone 1 builds on it.

Not done: content hasn't moved into `content/`, because textures were still copying. Modified times
come from the source files when copying, so they say nothing about progress. Creation times do.

## 2026-11-06: milestone 1, see a map

Copying finished and content moved into `content/`. The recount found 4,174 of 4,527 texture names at
their exact path, and 330 of 363 maps fully covered.

No `colormap.pcx` arrived, so the palette came from the content itself. `textures/new/q2.act` looked
right but has ten colours blanked to white, eight of them browns. The 887 PCX files that agree with each
other have the real values, which are now in `content/palette.act`.

Core now reads Quake 2 maps, meshes them, packs baked light into one atlas and decodes WAL textures. The
game draws the world and the moving brushes, with a fly camera. `--shot` saves a picture.

The whole-collection test earned its keep. It found 5,115 reversed triangles (0.15%) that a plain fan
would have made, and 155 of them were visible. Two causes:
- Some compilers merge surfaces into non-convex faces, such as an L shape in `revnem.bsp`. Faces now use
  ear clipping, which keeps every corner so no cracks open up.
- A few outlines run out to a point and straight back (`q2rounda`, `rene16`, `rene24`). Those spikes have
  no area, so they're dropped.

Final result over all 363 maps: 3,641,582 triangles, none visibly reversed, 65 hairlines under one unit
tall. Largest light atlas 2048.

Brightness: plain x2 was faithful but murky, because players of that era also raised their gamma. It's
2.6 now, set by eye on `q2duel5`, `ringbase`, `rcdm8` and `qkeep`. `MapMesher.UnlitValue` has to stay in
step with the shaders.

Frame rate: the first launch after a shader change showed 13-15 fps, which fits shader compilation.
Reruns of the same maps showed 99-132 fps. `ringbase`, one of the biggest maps, loads in about 500 ms.

Not checked: the fly controls by hand, since only screenshots were taken. Sky is a flat colour. Water
doesn't move and light styles don't flicker.

## 2026-11-06: milestone 2, movement

Core now has box collision against map brushes, a fixed 60 tick player move, and a small `Simulation`
that takes one command per player per tick. The game has a player, a smoothed camera, a tuning panel
(Tab) that saves to `user://tuning.json`, a fly mode (V) and a stand-in recoil gun on the left mouse.

Written from the plan's rules: air steering only rotates velocity, so strafe-jumping can't gain speed. A
hop's touch of the ground has no friction and charges speed for turning. Corner slide probes along the
surface that was hit, not across the direction of travel, which is why flat walls never trigger it.

Whole-collection tests found things no hand-written test would have:
- 16 mismatches between the tree and brute force, all in `rene34`. It has six zero-thickness sheets 16,000
  units wide. The tree lists them in only a few leaves, where they'd be invisible floors, so brushes with
  no volume are now dropped at load.
- Traces starting inside solid can disagree with brute force, because compilers leave brushes buried
  inside other brushes out of the tree. Players never start there, so that's allowed.
- 108 players ended a tick inside walls, in 527,549 ticks. Springing back from a squeeze could leave the
  body closer than the 1/32 surface gap, and from there a slow creep gave a fraction below -1, which the
  clipper's -1 start value read as "never entered". The start value is now negative infinity, and spring
  back has to leave the gap.
- A few spawn points are buried, or sit in pockets exactly 32 wide. Getting unstuck now tries a squeeze
  first, then any direction up to 64 units.

Final result: 115 tests pass. Tree against brute force is 53,100 traces on 354 maps with 0 mismatches, and
33,588 of those hit something. Random charging round 1,381 spawns for 552,400 ticks ended in solid 0 times.
Every spawn reached the ground. A player tick costs about 6 microseconds.

Found mid-session: `content/q2textures-master` is the high-res pack, with paths matching what maps ask
for. My earlier 239 count missed it because it had landed in a new folder.

Corrected a claim made while planning: crouch-jumping here doesn't lift the legs, as told to Matthew when
asking. It only shortens the body in mid-air.

Not checked: nothing has been played by hand. Input wiring is only proven by a headless smoke test that
drives the simulation directly, so keyboard, mouse, panel sliders and fly mode need a real try. All the
tuning defaults are first guesses. Doors and lifts aren't solid, so you walk straight through doors,
and anywhere only a lift reaches needs V to fly there.

## 2026-11-08: launcher

`start.cmd` is now the way in: double-click it and you land on `ringbase`, which replaced `q2duel5` as the
default map. If the game crashes, the window stays open so the error can be read. Checked with `--smoke-test`
launched the way Explorer does it, and with `--map=` still working. A real mouse double-click hasn't been tried.

## 2026-11-08: server movement settings

Matthew asked about making the tuning panel a server setting, announced publicly with a picture when it
changes. Agreed: the host alone changes it, the change applies at the next round, the game draws the
picture from a jump run with the old and new numbers, and the server list marks changed servers. It's in
PLAN.md and under milestone 7 in TODO.md. Nothing built yet.

## 2026-11-24: first play by hand

Matthew played `ringbase` by hand on 8, 17 and 24 November and says the movement feels good with every
default as it was. So `MoveSettings` is unchanged, and his `tuning.json` still holds the defaults. The
panel was opened and closed on the 17th with nothing moved.

One fix: the mouse is now grabbed when the game starts, where before looking around needed a click first.
The click that grabs it back after Esc no longer fires the test gun; firing waits for that button to come
up. Screenshot and smoke-test runs leave the mouse alone. It builds with no warnings, passes the headless
smoke test, and the 24 November run was on that build. 115 tests pass.

He did try clipping corners. It's far more forgiving than the Quake 2 he remembers, which he likes and
which was the point, so corner slide stays at reach 8 and speed 300. He tried the recoil escape as well,
hopping backwards while firing, and called it excellent. The test gun stays at a kick of 40 every 6 ticks,
capped at 700.

Still unverified: the log only records map loads, so it can't show which other features he tried. Nobody
has confirmed these by hand yet: squeeze, ladders, water, crouch, R respawn, V fly, and a slider change taking effect live. That's a TODO item for
him. Mouse speed is fixed at 0.1 degrees a pixel with no setting, and he didn't raise it.

## 2026-11-24: swimming can't build speed any more

Matthew swam in the lava under `ringbase` and called it pretty accurate. Lava, slime and water all swim the
same way, so that covers swimming. He couldn't find the map's water. The deep tank is about 360 units ahead
and to the right of spawn 7, one level down.

He also found that holding jump and forward at the surface, looking a little up, built speed: 260 for him. A
test pool showed it going further, about 300 looking level and 510 looking 45 degrees up. That's past a run,
which breaks the rule that only blasts, recoil and jump pads take you past one. The cause was bobbing: each dip
back into the liquid arrived moving down, which left the swim push room to add more. He chose to remove it.

Swimming now can't build flat speed past a normal swim (150). Speed brought in from outside, such as a blast,
is kept, and the liquid slows it. The bobbing test covers water, lava and slime at four angles, and it reached
301 before the fix. Climbing out onto a ledge still works. 120 tests pass, the build has no warnings, and the
headless smoke test passes. The change hasn't been played by hand yet.

On `rexro` he squeezed between wooden walls and sent a picture showing the full 4 units of squeeze holding
while he stood in the gap. So squeeze works by hand, at amount 4 and speed 60. Ladders work too: he climbed the one behind spawn 2.

Back on `ringbase` he sent pictures standing, crouched and flying above the map, and reported respawn working
and gravity set to 200 taking effect live. So crouch, V fly, R respawn and the panel's sliders all work by
hand. Everything in milestone 2 has now been tried by hand except the swim cap.

His `tuning.json` was left with gravity at 200 after that test, so a launch from it floats until he presses
"Reset all to defaults" on the panel, which he'll do himself.

## 2026-11-24: milestone 3 planned

Checked what the tuning session left: defaults unchanged, the mouse grab and swim cap look right, and 120
tests pass. Asked Matthew about milestone 3. Agreed: it covers maps and textures only. Sounds wait for guns
(milestone 5) and models for bots (milestone 6), so each is built against something that uses it. Original
textures stay smooth, a switch flips between high-res and the originals, and a map list at start replaces
typing `--map=`. Split into three sessions in TODO.md: 3a the map bake, then 3b textures and 3c the map list.

## 2026-11-24: milestone 3a, map bake

Maps now load from our own baked file. The first time a map is played it's baked to
`cache/maps/<name>.bake`, and after that the bake is loaded instead of the `.bsp`. A bake holds the
meshes, the light atlas, the collision tree and brushes, the entities, and the title and author. It's
keyed on a SHA-256 of the map's files and a bake version (`BakeFile.Version`, now 1), so changing either
bakes it again. The file is a list of tagged sections, and a reader skips any it doesn't know, so bot paths
(milestone 6) or sky surfaces (3b) are a new section plus a version bump. `index.json` beside the bakes
lists each baked map's name, hash, source `.bsp`, title, author, and which map it's a copy of.

Override files turned out to be two kinds. Each is a set of flags, a 64-byte map path, and the entity text
with its length in front (all 25 have flags 5). 13 replace the entities of a map that's there. The other 12
have no `.bsp` of their own and name another map's, so `q2dm1-nade` plays `q2dm1.bsp` with its own items.
Those now load by their own name. Eleven of the 12 are edits of `q2dm1` to `q2dm7`, and the twelfth is
`q2rdm2_jaquio`.

Copies: when maps are baked from exactly the same files, the name that sorts first is kept and the others
point to it. That finds 8: the six renamed `.bsp` pairs (`q2rdm2` = `q2pduel7`, `q2pduel1` = `q2duel1`,
`q2pduel10` = `q2duel8`, `q2e1m1a` = `q2e1m1`, `q2ht1` = `q2ht`, `roguesedge` = `rdm14`), and two override
variants that match another byte for byte (`q2dm1-arenaquad` = `q2dm1`, `q2dm1x` = `q2dm1-roofquad`). Which
name to keep is my guess, and it's one line to change.

Titles and authors come from the worldspawn `message`, because no map has an author key. The title is the
first line and the author is whatever follows the first "by", after turning the game's coloured letters and
decorations back into plain text. 330 of the 375 maps get a title and 174 an author.

Load times on `ringbase`, headless, three runs each. The first load bakes in 115 to 121 ms and takes 270 to
280 ms in all. Later loads read the bake in 22 to 23 ms and take 180 to 190 ms in all. The rest is textures
and Godot's meshes, and 3b's texture bake should cut the textures part. The `ringbase` bake is 5.3 MB, and
the whole collection would be 632 MB against 389 MB of `.bsp` files. The largest is `risc2` at 7.9 MB.
Baking all 375 takes about 3 s.

Checked:
- 162 tests pass: the 120 from before unchanged, and 42 new. The build has no warnings.
- Every map in the collection bakes, reads back, and matches what's built straight from its files to the
  bit: meshes, light atlas, collision and entities. 15,000 traces against both agree exactly.
- Movement is unchanged. The previous commit, built on its own, and this one end the smoke test's 240 ticks
  of hopping at exactly the same position and speed from spawns 0, 3 and 6 on `ringbase`.
- A changed `.bsp` or override bakes again, and so does a damaged or half-written bake. The index rebuilds
  itself from the bakes if it's missing, damaged, or misses one.
- `q2dm1-nade` loads by name, and the Quake 1 map still says it isn't a Quake 2 map.

Not checked: nothing was played by hand or run in a window, so the times above are headless, where Godot's
side of loading costs less. Collision still covers only the world. The doors' and lifts' brushes are in
the bake, ready for milestone 4.

## 2026-11-24: 3a checked

Checked 3a from the planning session: 162 tests pass, the build has no warnings, and a headless smoke test
on `q2duel5` (not baked before) baked it and passed. The smoke test ends at exactly the same position and
speed on the commit before 3a, run in a throwaway worktree, so the bake didn't change movement on that map
either. It does differ from the 6 November run, because the swim cap changed it in between.

3b and 3c will run one after the other, not side by side as planned, since they'd have to share this
folder. 3c goes first: it's smaller, and a map list makes every later test easier to launch.

## 2026-11-24: milestone 3c, map list

Built in its own worktree, side by side with 3b. The game now opens on a map list unless `--map=` is
given. Asked Matthew first, in two rounds, and he took every recommendation:
- Titles: a quick read rather than baking all 375. The list reads each map's header and entity text,
  where the title and author are, and hashes a map's files only when another map's are the same size,
  to find copies (16 maps). It takes about 0.2 s for all 375 once the files are in the disk cache (150
  to 230 ms over several runs), and about 0.5 s the first time after a build. Nothing is written.
- Copies: the shortest name is kept, then the one that sorts first. That keeps `q2rdm2` over
  `q2pduel7` and `q2dm1x` over `q2dm1-roofquad`. The other six are as before. The bake's index uses the
  same rule now (`MapCopies`).
- The 9 maps without deathmatch spawns are hidden: `q2_ctfb1` (a CTF map), `q2dm1-1`, `quad`,
  `quadshot`, `recon`, `remains`, `risc1`, `risc2` and `robbie1`. `--map=` still loads them.
- The original levels and their edits are listed like any other map. Keeping them out of tuning is
  about what movement is tuned on, not what can be played.
- Look: one list sorted by title, with the author and file name beside it, and a search box that keeps
  the keyboard. Typing filters by title, author or file name, and every word has to match. Up, Down,
  Page Up and Page Down move, Enter or a double-click plays, Esc clears the search. A map with no title
  shows its file name. The sort skips punctuation in front of a title, so `'The Edge' - Modified` files
  under T. That was my call after the first picture put three such titles at the top.
- Esc in a map opens a menu: Resume, Map list, Quit. It replaces Esc just freeing the mouse. Esc again
  resumes, and Esc with the tuning panel open closes the panel. The world keeps running behind the
  menu, as it does behind the tuning panel. Only your input stops.

358 maps are listed: 375, less 8 copies and 9 without spawns. The list is read afresh each time it
opens, so a map dropped in while playing shows up on the way back, and coming back from a map
highlights it. A map that won't load, picked from the list or named by a bad `--map=`, brings the list
up with the error under it.

`--smoke-test` and `--shot` still skip the list and play `ringbase` unless `--map` names another map.
Two flags were added for checking without hands. `--list` opens the list anyway: the smoke test then
picks the map from the list, goes back through the Esc menu, and picks it again before hopping, and
`--shot` takes a picture of the list. `--menu` opens the Esc menu in a `--shot` picture. The smoke test
now hops in a simulation of its own, built from the loaded map the same way as the player's, so frames
that pass while the list is in use can't move its start.

Checked:
- 182 tests pass: the 162 from before, one of them changed for the new copy rule, and 20 new. The build
  has no warnings. A whole-collection test checks the quick read agrees with the bake on every map:
  name, `.bsp`, title, author and copy.
- The headless smoke test on `ringbase` from spawns 0, 3 and 6 ends at exactly the same position and
  speed as on the previous commit, built in a throwaway worktree. Through the list it ends at the same
  spot both times, before and after going back through the Esc menu.
- Headless: a plain launch opens the list with 358 maps. A bad `--map=` opens the list with the error,
  and the smoke test still fails with exit 1 on it. `q2dm1-nade` plays through the list, and a hidden
  copy (`q2pduel7`) can't be found in it.
- Two pictures in a window, which Matthew OK'd: the list, and the Esc menu over `ringbase`. Both looked
  right. The punctuation sort came after the pictures and is checked by a test only.

Not checked: nothing was played by hand. Typing in the search box, the arrow keys, Enter, double-click
and the menu's buttons have only been run by script or headless, and grabbing the mouse after Resume
hasn't been tried. The read times were measured with the maps already in the disk cache, so the first
start after a reboot will be slower.

## 2026-11-24: milestone 3b, textures and skies

Built in its own worktree beside 3c. Textures and skies now load from our own baked files, the high-res
pack swaps in where it fits, T flips between high-res and the originals, and skies are drawn.

Asked Matthew in two rounds, and he took every recommendation:
- Skies: each map's own sky box from `content/env`, drawn at infinity behind its sky surfaces, which still
  hide what's behind them, as in the original. A map naming no sky gets Quake 2's default, `unit1_`. The
  46 maps that set a slow spin (`skyrotate` about `skyaxis`) keep it.
- The key is T. The choice is saved in `user://options.json`, a new per-player options file that invert Y
  and mouse speed can join later. High-res is the default.
- 16 high-res pictures don't have their `.wal`'s shape (384 x 128 for a 256 x 256 wall, for instance).
  They're left out, so those names keep the original.
- Second round, after the first pictures: the pack's skies aren't remakes. Its `unit1_` to `unit9_` are
  one mountain range in two tints, where Quake 2's are red skies with towers and statues, and `unit1_` is
  the default, so about 190 maps would have changed look. Matthew chose to use a pack sky only when it
  looks like the original. Each side shrunk to 16 x 16 differs by 1 in 255 for `night1` and by 91 to 101
  for the unit skies, so the limit is 32. Today only `night1` swaps in. (I told him the pack had 10
  skies. It has 9.)

How it works. Each texture name bakes to its own file, `cache/textures/original/<name>.tex` or
`cache/textures/highres/<name>.tex`, already decoded and mipmapped, so maps that share textures share
bakes. Skies bake to `cache/skies/<set>/<name>.sky` as six cube map faces. Like maps, each file holds a
SHA-256 of its source files and `TextureFile.Version`, and bakes again if either changes; the sources are
read on every load, but only to hash them. A high-res bake keeps the `.wal`'s size, which is what the
map's texture coordinates are measured in. A rejected pack sky bakes as an empty file, so the comparison
isn't made again. The bake file uses the same tagged sections as map bakes, now shared in `BakeSections`.
The PNG, Targa and PCX readers are our own, in Core, so they're tested without Godot. Sky faces are now
meshed, so `BakeFile.Version` is 2 and every map bakes again (the whole collection grows from 632 to
639 MB).

The texture index used to list all 31,082 `.wal` files on every map load, about 100 ms. It now checks
the exact path first and only lists the folder when a bare name is needed (33 maps).

Sky orientation. Quake 2's six pictures aren't named from one viewpoint: looking east you see `rt`,
looking north `bk`. The table was checked on all of `content/env` before writing any code: with it,
neighbouring sides join with no more change than between neighbouring pixels (median 3.0 against 3.2),
and with two sides swapped the change is five times bigger. In a window, the view north on `rota4c`
matches `unit1_bk.tga` the right way round.

Load times on `ringbase`, headless, the base commit and this branch alternating over 6 rounds:
- Base: 206 to 229 ms in all. (Earlier the same evening it measured 183 to 190 ms; the machine's speed
  moves.)
- Originals: 121 to 134 ms. High-res: 158 to 183 ms, with 75 of its 86 textures from the pack.
- In a fast round, textures and meshes took 82 ms with originals: 26 ms reading bakes and hashing their
  sources, 6 ms handing pictures to Godot, and the rest building meshes, which 3b didn't touch. High-res:
  127 ms, of which 49 and 18.
- The first load bakes. `ringbase`'s high-res set took about 0.5 s, and the first flip to the originals
  85 ms. Its bakes come to 31 MB for both sets.

Content findings:
- The maps' drawn faces use 4,188 texture names. 4,011 have a readable `.wal`, 1,331 come from the pack,
  and 177 are the checker stand-in, 2 of those because their `.wal` header is bad (`textures/blue1.wal`,
  `textures/e2u3/green0_1.wal`), as before.
- Baking every texture would take 239 MB for the originals and 903 MB for high-res.
- 375 maps name 46 skies. 7 have no pictures and show the flat colour: `bonechill512_` (`q2_q3dm1` and
  its two betas), `pbsky3` (`q2dm1_mcp`), `q3dm7`, `nuke2` (`railpit`) and `unit1` (`return_dm1`).
- Damaged sky files: the five `env/london/*.tga` are cut short and `env/mountainlakes*.tga` lost bytes,
  probably to a text-mode copy (the 2002 copies in `env/death_jump` are intact). Their `.pcx` copies are
  used instead.

Checked:
- 247 tests pass after merging 3c: its 182 and 65 new. The build has no warnings.
- Every texture the maps use bakes, reads back from disk unchanged, and the originals match the old
  loader's pixels exactly. Every high-res bake keeps its `.wal`'s size and shape.
- Every sky in `env` and the pack (251 names, 246 boxes) bakes and reads back. 3 don't join at their
  edges, all because of their pictures: `teehee_` is a joke collage ("I'm too lazy to make a bottom"),
  `hell1`'s bottom doesn't match its walls, and `city_`'s ground is busy. The test allows 5%; a layout
  mistake would break nearly all of them.
- Our readers against Pillow, on every image the game might read: all 1,882 PNGs identical; 1,459 Targas
  identical and 10 refused by both; 1,373 PCXs identical, 66 refused by us because they have no palette
  (Pillow guesses greyscale; their `.tga` copies are used), and 1 refused by Pillow only. Two fixes came
  out of it: Targa alpha only when the header says there is some, and a packet running past the end of
  the picture counts as damage.
- Movement is unchanged: the base commit and this branch end the smoke test's 240 ticks of hopping on
  `ringbase` (spawn 0) at exactly the same speed and position.
- The smoke test now flips the textures both ways, headless, and both smoke tests pass after the merge,
  including 3c's route through the map list and back.
- Pictures in a window, after telling Matthew: high-res walls on `q2duel5`, its sky in both sets, and the
  skies on `rota4c` and `railasnail`. All looked right: upright, unmirrored, joined, in full colour.

Not checked: nothing was played by hand. The T key has only been run through the smoke test's flips,
never pressed, and the spin hasn't been watched. High-res was judged from a few pictures. `--pitch=` was
added for those pictures, and `--textures=original|highres` sets one run's textures without saving.
The whole-collection texture test needed the .NET heap capped (`DOTNET_GCHeapHardLimit`) once, while the
laptop was down to 0.4 GB of free memory with another project's game running; with 1.3 GB free the
whole suite passed without it.

## 2026-11-25: milestone 4 planned

Counted the map objects in all 363 maps (table in TODO.md). Lifts, doors and teleporters lead, each in
well over a third of them. Asked Matthew, and he took every recommendation: teleporters keep your speed,
turned to face the exit; jumping off a moving lift or train keeps its speed; teleporters get our own
glowing pad, since the original's model isn't in the content and isn't ours to ship; and sounds move from
milestone 5 into milestone 4. Split into 4a sounds and 4b triggers and teleporters, side by side in
worktrees, then 4c moving things, which needs both. Things that need damage wait for milestone 5.

## 2026-11-25: milestone 4a, sounds

Built in its own worktree beside 4b. Sounds now bake to our own format and play in the world, starting with the
maps' ambient sound spots.

Asked Matthew one round, and he took both recommendations:
- Loops fade as in the original: every looping sound is at full volume within 80 units and silent by about 413
  (the original's "static" fade), whatever the map's attenuation and volume keys say. The keys only shape one-off
  sounds. 3,758 loops start on, and 2,217 of them set no attenuation, so following the keys would have made busy
  maps far louder than their authors ever heard them.
- Sounds are cut off as in the original: a loop is heard only within 400 units, and only when its spot is in the
  map's visibility data from around your eye (the PVS). A one-off is heard only where its spot can be heard (the
  PHS), unless it's heard everywhere. Maps now bake their visibility data for this (`BakeFile.Version` 3), so
  every map bakes again once.

The sound folder holds 2,877 `.wav` files. 2,860 are 8- or 16-bit mono PCM. 3 are 16-bit stereo, 1 is 24-bit
stereo, 1 is 32-bit float and 1 is IMA ADPCM. 11 aren't WAV files at all (ten are config text), and 4 hold no
samples. Rates run from 5,500 to 88,200 a second, and 196 files have a cue point.

How it works. Our own reader (`WavReader`, in Core) reads 8-, 16-, 24- and 32-bit PCM and 32-bit float, mixes
any channels down to mono, and keeps the loop points the original used: the first cue point, and the length in a
"mark" label after it, which can end the sound early. It refuses compressed formats and broken files with the
reason. Each sound bakes to `cache/sounds/<path>.snd` as 16-bit mono at its own rate, keyed on a SHA-256 of the
`.wav` and `SoundFile.Version`, in the same tagged sections as maps and textures. A map's name for a sound becomes
a file as in the original: `.wav` is added if missing, and case and leading slashes are forgiven, as Windows did.

The simulation says what to play through `Simulation.Sounds` (`SoundEvents`, in a file of its own). One-off
`SoundEvent`s wait until the game takes them, and loops are state with an on switch and a position. A one-off
from the same emitter cuts off the one before, for doors' start and stop sounds. `TargetSpeakers.Start` reads a
map's speakers and adds their loops, on if they start on (flag 1). Loops that start off and speakers that play
once wait for 4b, which only has to call `TargetSpeakers.Use` (written and tested, not called yet). The 11
speakers marked not-in-deathmatch (flag 2048) are left out, as in the original.

In the game, `WorldSounds` turns bakes into Godot streams and places a player for each loop you can hear. Which
sounds you hear and how loud is worked out in Core (`Hearing`, `LoopMix`, `SoundFalloff`), so Godot only places
and pans them. Copies of one loop add up but stop at full volume, since the original mixed them into one channel.
The original capped each ear separately, and capping the total is close to that. A loop that starts playing picks
up where its sound has got to by the clock, so copies stay in step. The overall volume is 0.7, the original's
default.

Content findings:
- The 375 maps name 244 different sounds: 4,111 speakers, 11 trains and one worldspawn (`risc1`). 228 bake. The
  other 16 are all missing files, such as `world/pump.wav` (`q2rdm8`), three in `q2frag1`, and Quake 3 style
  names like `sound/world/fire1.wav` in `q2_q3dm1`.
- All 228 are 8- or 16-bit mono PCM, and 34 have a cue point. Their bakes take 41 MB.
- 18 speakers in the `.bsp` files sit inside walls. The original never played them, and neither do we.
- 355 of the 363 maps have visibility data. `risc2` has the most clusters, 4,169. It brings the whole
  collection's bakes to 692 MB, up from 639.
- `misc/mm.wav` is cut short, and plays what's there.

Checked:
- 303 tests pass: 247 from before and 56 new. The build has no warnings.
- Every sound the maps name bakes, reads back from disk unchanged and matches decoding its `.wav` directly, or is
  refused with its reason. Every `.wav` in the sound folder reads (2,861) or is refused with a reason (16).
- Our reader against Python's own `wave` module on every file: 2,857 identical. The 3 that differ run 6 samples
  longer in ours, because their RIFF headers say the file ends 12 bytes before it really does. We read to the
  real end, as the original did. Python can't read float, and refuses everything we refuse.
- Every map's visibility data unpacks, covers all its leaves' clusters, and bakes and reads back byte for byte.
- Headless smoke tests pass on `ringbase`, on `redpen` (68 loops on, 2 heard from the first spawn, and a test
  sound played through the events), and through the map list.
- Matthew listened on `redpen` in a window and said it sounds right. He also went on to `q2dm8` from the list,
  and the log shows no errors.

Not checked: no one-off sound has been heard, because nothing plays one yet. They're tested in Core and run
headless only, and a sound heard everywhere (attenuation -1), which plays unplaced, hasn't run at all. Movement
wasn't compared with the previous commit: the simulation only gained the sounds property, and the bake tests
still match collision to the bit. Closed doors don't cut sounds off yet, which waits for doors in 4c.

Fixed after review from the planning session, in two goes: quitting with sounds playing made Godot warn "6 ObjectDB
instances were leaked at exit" on `redpen`. `--verbose` named them: a WAV stream and its playback for each sound
playing. Godot's 4.7.1 source explains why. A stopped playback stays in the audio server's live list until the
audio thread next mixes, about every 93 ms headless (4,096 samples at a time), and any still in that list at exit
leak. A playback the audio thread has dropped is freed by the main thread a frame later, or with the audio server
at exit. My first fix waited 0.1 s before quitting, which is right on the edge: the planning session saw the
warning in 3 of 4 runs while the machine was busy. Now every way out goes through `Main.QuitGame`, which stops each
player, clears its stream, and waits until two mixes have started since the stop (the time since the last mix
only goes down when a new one starts). That means one whole mix has run, then it waits one more frame. A 3 s timer
is only a backstop, for a machine with no audio running. The window's close button goes through it too, so
Godot's own quit on close is off. Checked: 10 runs in a row on `redpen` and 12 more with four running at once,
no warning in any, each quit waiting 111 to 187 ms. Also clean on `ringbase` and the map-list route, and a bad
map still exits with 1. Not checked: the close button, which needs a window. `--quit-after N` still warns,
since it quits from inside Godot before any of our code runs; only tests quit that way. While checking, the
smoke test's hop came out differently from earlier in the day: `tuning.json` was saved at 16:33 during
Matthew's listen, with `Accelerate` 13 where the default is 10.

## 2026-11-25: milestone 4b, triggers, teleporters and push zones

Built in its own worktree beside 4a. Maps now have live objects, spawned from the bake's entities and run
inside the simulation at 60 ticks (`SimpleFps.Core/Objects`), so online play later needs no rewrite.
Written from how the entities are documented to behave, not from the original game's code.

What's in:
- Names and targets: firing sets off everything its `target` names, after its `delay`, takes out what its
  `killtarget` names, and shows its `message` to the player who set it off. A chain 64 deep is a loop in the
  map and is cut off. Entities flagged as not in deathmatch are left out (677 across the collection).
- `trigger_multiple` (with `wait`, 0.2 s if unset), `trigger_once`, `trigger_relay`, `trigger_counter`
  ("2 more to go..."), `trigger_always` and `func_timer` (with `random`, `pausetime` and switching on and off).
  The documented flags work: starts off until used, players can't set it off, and a trigger with an angle
  only fires for someone facing that way. Random spreads come from a fixed seed, so a server and its clients
  will agree.
- Teleporters (`misc_teleporter`, and the one `trigger_teleport`) go to the first entity their target names,
  of any class, as the original did, which is how 30 teleporters aimed at `info_notnull`, `path_corner` and
  the like still work. As Matthew chose: your flat speed comes out pointed the way the exit faces, you face it
  too with the view levelled, and up and down speed is kept. Most exits leave your feet exactly on the floor,
  so arrival lifts you by the smallest step that's clear (1/32 of a unit for 70 of them, up to 24 for a few).
- Push zones set your velocity on every tick you're in them, at the map's direction (an angle of -1 is up,
  -2 down) and its speed times ten, as the original read it. The four with no speed, which the original took
  as 10,000, are held to 4,000, the fastest any map asks for by number. My call, not Matthew's. The push-once
  flag works.
- Hurt zones are found and kept, with their damage and on/off flags, ready for milestone 5. They don't hurt.
- Touching uses each brush model's box, with both boxes grown by a unit, as the original did. The old pad's
  touch box is small, so you have to step near a pad's middle.
- Classes not built yet are listed once per map in the log, with counts. Items lead, then `target_speaker`
  (4a) and `func_plat` (4c).
- The game draws our own pads, as Matthew chose: a glowing disc with a small light that casts no shadow at
  each way in, and a plain dim disc at each way out. For the light to show at all, the world shaders now take
  small run-time lights on top of the baked light, which milestone 5's moving lights need anyway. Map messages
  show in the middle of the screen for three seconds, which Matthew chose too. Each teleport and push is logged
  with speeds.

Checked:
- 296 tests pass: the 247 from before and 49 new, over small worlds, plus a whole-collection check. The build
  has no warnings.
- The collection check spawns all 375 maps without errors, touches every trigger and runs ten seconds of
  timers. Every teleporter with a target finds its exit, and a body fits somewhere touching each one (one on
  `rez1` only crouched, in a 52-unit alcove). Five teleporters have no target and go nowhere (`q2lt1`, and
  four on `ra2map20`, whose arena mod placed players itself). Two exits on single-player `q2e3m1` stay blocked
  after lifting and are left to movement's unsticking.
- Movement is unchanged away from objects: the smoke test on `ringbase` ends at exactly the same position and
  speed from spawns 0 and 3 with the map's teleporter live in its simulation, and a test runs 600 ticks of
  hopping and firing beside live objects that never touch the player, matching a plain simulation exactly.
- The world under the new shaders matches the old unshaded look to the pixel in windowed screenshots of
  `q2duel5` and `rexro`, and settled fps is the same (144 and 145, old and new shader runs alternated).
- Matthew played `q2pduel1` and said both work well. The log shows 8 teleports, each coming out at the speed
  it went in, facing its exit; a sideways push at 400; and the jump pad's 900 up, then 300 onto the upper level.
  He found you can get back down past the jump pad if you time a fall near its edge. Simulating 64,000 drops,
  some steered, into that shaft found no way down through a push zone itself: the zones fill only part of the
  shaft, and the open part beside them leads down. The original used the same rule, so it's the map as built.

Not checked: the pad's light strength and the exit disc's dimness weren't commented on. Telefrags, damage in
hurt zones, and the teleporter's and push zone's sounds wait for later (TODO.md). Doors, lifts and anything
else that moves or blocks is 4c's. `q2dm1_mcp` aims two push zones at targets, a feature of a later game; here
they push along their angle as the original did.

## 2026-11-25: 4b, push zones reworked by hand

After the first hand test Matthew asked for jump pads that don't catch you unless you're on the pad, and we
worked it out over five rounds on `q2pduel1` and `q2ztn3dm1`, each one simulated before he played it. Where
it ended (`PushZone.Acts` and `KeepingSpeed`):
- A push zone takes hold of you only when you're on its own floor, or moving up through it, and keeps hold
  while you stay in it. Its floor is the highest ground inside its outline, found as the map loads, from 32
  above its top (some pads are buried in the floor slab you stand on) to 256 below its bottom (some float).
  So you can fall through a pad, land on its floor and be thrown back up, and a ledge at a pad's edge doesn't
  throw or push you just because your head is in the zone. On `q2pduel1` you can now walk off the upper
  ledge down the jump pad's shaft, which the original's zones guard twice.
- Every zone judges you as you were when the tick's touching began, so zones touched together don't depend
  on which is checked first. The first walk-in build got this wrong: from `q2pduel1`'s corridor you touch the
  column, the strip beside it and the carry zone at once, and the carry zone let go as you started to fall.
- A jump pad keeps your speed while you hold any movement key (Matthew): it sets your climb, and across you
  go at your own speed or the pad's sideways speed, whichever is faster, heading the way the two add up. Let
  go and it throws you as the map says. On `q2ztn3dm1` that keeps a 300 run through a pad that used to cut
  it to its own 88.
- "Push zones as in the original: catch you anywhere" on the tuning panel (`MoveSettings.OriginalPushZones`,
  off) brings back the original's zones, which act on anyone touching them and set your speed outright.
- The push log line says whether you were standing or crouched, and on the ground or in the air.

Checked:
- 319 tests pass, and the build has no warnings. A test on `q2pduel1` itself walks and crouches off the ledge,
  launches from the pad, walks in from the corridor, and checks the original rule turns you back at the edge.
- Across the collection, every spot you can stand on inside a jump pad still throws you (2,593 of 2,617),
  except 24 that are ledges at the edge of a pad's shaft (`q2pduel1`, and `raingod`'s four pits), which is the
  point. All 179 standing spots in sideways and downward zones still push you. 116 of the 132 jump pads have
  their floor found; the rest count anyone with their feet in or just under them.
- The smoke test on `ringbase` still ends at exactly the same position and speed from spawns 0 and 3.
- By hand: Matthew crouched off `q2pduel1`'s ledge down the shaft (the log shows the pad throwing him from its
  floor, crouched), walked into the pad from the corridor and said it works now, and ran onto `q2ztn3dm1`'s
  pads holding forward and said his speed carries through (the log shows 300 across, 715 up). He finds it
  more nuanced now: hit a pad at full speed and you can run into the wall ahead before you're up top, so some
  pads want you a little slower and others faster. He likes that as a skill, so it stays.

Not checked: walking off `q2pduel1`'s ledge standing up, by hand. Sideways wind and carry zones on other maps
no longer push you while you fall through them, which no one has tried; `q2e3m5`'s chains of pushes are the
likeliest to notice. Matthew also looked at `q2dm2` (an original level, kept out of tuning) from the main
folder, which runs `master` without 4b: its lifts are `func_plat` and `func_train`, which 4c builds.

## 2026-11-26: milestone 4c, moving things

Built in its own worktree once 4a and 4b were merged. Doors, lifts, buttons, trains, spinning things, walls and
pools are live in the simulation at 60 ticks (`SimpleFps.Core/Objects`), written from how the entities are
documented and seen to behave, not from the original game's code.

Asked Matthew one round, and every recommendation was taken:
- Doors and lifts back off when you're in their way, as agreed. Trains, spinning things, crusher doors and doors
  that never close again wait for you to move instead, since the original's kept pressing and hurt you.
- Leaving a moving thing keeps all of its speed, whichever way you leave: jump, walk off an edge, or step onto the
  floor. So a lift going down gives a weaker jump, and a train throws you off its side. Landing on one takes its
  flat speed off yours, so a player's own speed is always relative to what they stand on, and jumping in place
  on a train lands you back on it.
- A spinning floor (`q2pduel5` has three) carries you round without turning your view.
- A triggered sound spot whose file has a cue point loops on for good once set off, as in the original. That's 4
  speakers in 3 maps (`risc1`'s two hums, `q2start`'s hum and `refuge`'s drip), all sounds made to loop. The
  other 10 one-off speakers with cue points have no name, so nothing can set them off.

How it works. Every entity with a brush model of its own is a brush object with a pose: a position and pitch, yaw
and roll. Players move in a collision world (`MoverCollision`) that sweeps the world's brushes and then each
brush model in its own space where it is now, turning the hit back. A turned model is swept with the body's box
unturned, as the original did, which is exact at right angles and a little generous in between. Point contents
include them too, so a `func_water` pool is water you swim in. After players move each tick, every brush object
that wants to move proposes its next pose. It carries whoever stands on it and shoves whoever it would move into
by the same move; if that leaves anyone stuck, nothing moves and it's told it's blocked. A rider the move would
leave stuck but who isn't in its way is left behind, as on a lift going down past a ledge. Players remember the
brush model underfoot (`PlayerState.GroundMover`), which is how riding and the speed rule work.

What's in:
- `func_door` slides along its angle, its size less `lip`, at twice its `speed`, as the original moved sliding doors
  in deathmatch. `func_door_rotating` swings `distance` degrees about Z, X or Y. `func_water` moves like a door and
  blocks no one. All three open when used, close after `wait` (-1 never), and toggle with flag 32. A door with no
  name opens when you come within 60 units of its sides, at most once a second, so standing by it keeps it open.
  Doors in a `team` move as one, with speeds shared out so all arrive together, and only the first is heard. A
  named door with a `message` says it when touched, every five seconds, until it's used. A door fires its targets
  each time it starts opening.
- `func_door_secret` steps back by its own size, pauses a second, slides along its angle, and after `wait` (5 if
  unset) comes back the same way. Only one with a name can open now; one without opens to a shot.
- `func_plat` rests at the bottom and calls itself up when you stand over its top. It goes down 3 seconds after
  reaching the top, or a second after the last person steps off, so you ride up, never down, as in the original. A
  named lift waits at the top until used. Its `accel` and `decel` are read as the original read them, ten times the
  number in units a second squared, so the 145 lifts that say 500 get going almost at once, and one that says
  nothing takes 0.4 seconds to reach speed.
- `func_train` runs its `path_corner`s with its lowest corner on each, firing each corner's `pathtarget` and waiting
  its `wait`. A wait of -1 stops it until it's used again. A corner's `speed` changes the train's, flag 1 on a
  corner is jumped to, and where several corners share a name it picks one from the map's fixed sequence.
- `func_rotating` spins at `speed` degrees a second and starts or stops when used. `func_button` is pressed in by
  touching it (only one with neither a name nor `health`) or by name, fires its targets once in, and comes back
  after `wait`. `func_wall` is simply there, or comes and goes when used. `func_areaportal` is a portal doors open.
- Things taken out by a killtarget vanish, and stop their moving sound.
- The game draws each brush object where the simulation has it, between ticks as the camera is (`MoverView`). A
  lift's carrying is left out of the camera's smoothing of steps, which would otherwise trail behind on a lift.
- Sounds: doors' `doors/dr1_*` unless `sounds` is 1, lifts' `plats/pt1_*`, a train's `noise` while it moves,
  buttons' `switches/butn2` unless `sounds` is 1, and pools' `world/mov_watr` and `stp_watr` (sounds 1 or 2). Start
  and stop sounds come from the middle of the thing and are heard wherever distance allows, as the original sent
  them to everyone; a moving loop is heard from wherever any part of the thing can be seen. Teleporting plays
  `misc/tele1` at both ends, and pads hum (`world/amb10`), as the original's did. A push zone's `misc/windfly`
  follows the player it caught, at most every 1.5 seconds. Every message plays `misc/talk1`, or a trigger's own
  `sounds` (1 secret, 2 talk, 3 a click), as in the original, where a trigger's sound only came with its message.
  A one-off whose file has a cue point loops from there until a sound from the same thing cuts it, which also
  makes a pool's moving sound last until its stop sound.
- Closed doors cut sound off: maps now bake their areas and area portals (`BakeFile.Version` 4, so every map bakes
  again once). Every portal starts closed, as in the original, and a door opens its portals while it's away from
  where it was built. A sound is heard only when its area and the listener's are joined.
- Brush entities with keys nothing reads list them once per map, and the things that need a shot are listed.

Content findings, from the new collection test: 300 of the 375 maps have brush objects: 1,096 `func_door`, 566
`func_wall`, 388 `func_plat`, 348 `func_button`, 218 `func_door_rotating`, 173 `func_train`, 81 `func_door_secret`,
79 `func_rotating` and 26 `func_water`. 182 area portals in 22 maps. Set off and run for 15 seconds, everything
moves except walls and about 50 doors, buttons and trains whose move comes to nothing (a `lip` as big as the door,
or a path with nowhere to go). Waiting for shots: 88 buttons, 207 doors and every secret door with no name. Keys
nothing reads, by maps: a lift's `wait` (13), a swinging door's or secret door's `lip` (11 and 8), a train's
`sounds` (8), and a few typos such as `minelight`.

My calls from memory of the original, worth a look if something feels off (also in TODO.md): sliding doors at twice
their speed; a button with no `wait` back after 3 seconds, though its notes said 1; the lift `accel` reading; a train
stopped at a corner that waits for ever carries on when used again, where the original's stayed put unless it had
flag 2; a use aimed at the second door of a team works the whole team, where the original ignored it.

Checked:
- 429 tests pass: the 375 from before and 54 new, over small worlds of boxes: each mover type, collision with
  moved and turned models, riding, shoving, backing off, waiting, the speed you keep jumping off a lift or a train
  and walking off one, area portals, every sound, unknown keys, and a whole-collection run. The build has no warnings.
- Headless smoke tests on `ringbase`, `redpen` and `q2pduel1` end exactly where they did on master (speed 209 at
  <140.03125, 693.5033, -65.69096>, speed 103 at <1564.2627, -2463.7998, -375.96875>, speed 209 at <-249.76724,
  -487.52664, 480.86456>). `ringbase`'s 4 trains and `redpen`'s doors and lifts run, but none crosses the hop's path.
  `rene09` and `rene16` pass too.
- By hand, Matthew said lifts and doors work on `rene09`, and the train works: jumping in place on it lands you
  back on it. On `redpen` buttons work, and pressing against a named door showed its message, "Closed by Prison
  Security". Matthew also opened `q2dm8`, `q2dm2` and `q2e2m7` from the list (original levels, so kept out of tuning).
  None of the five game logs shows an error.

Not checked by hand: a lift launch (jumping while a lift rises), walking off a moving train, the swinging door,
closed doors cutting sound off, and how the view looks while riding. Nobody has commented on the sounds yet. All of
those are covered by Core tests only. The calls I made from memory of the original haven't been compared with the
original game. Crushing and everything that opens to a shot wait for milestone 5, and `func_plat2`,
`func_conveyor`, `func_object` and `trigger_elevator` aren't built (TODO.md).

## 2026-12-06: milestone 4 merged

All three parts are on `master`, each checked from the planning session before merging, with Matthew's OK each time.
- 4a (sounds): the first fix for a "leaked at exit" warning relied on a 0.1 s wait and still leaked in 3 of 4 runs
  here, so it went back; the second waits for the audio thread and held over 5 runs.
- 4b (triggers, teleporters, push zones): clashed with 4a in five files, only where both had added side by side.
  Both sides kept. 375 tests passed on the merge.
- 4c (doors, lifts, trains, buttons): a plain fast-forward. 429 tests pass, the build has no warnings, and headless
  smoke tests on `ringbase`, `redpen` and `rene09` end where they did on the branch.

Still open from milestone 4 are Matthew's hand checks in TODO.md (a lift launch, walking off the train, the swinging
door, doors cutting sound off, the view while riding, the teleporter pad's brightness). Milestone 5, guns, is next,
and it carries everything that needs a shot or does damage.

## 2026-12-06: milestone 5 planned

Planned with Matthew in one round of questions. He took every recommendation:
- Five guns to start, one per kind, all our own designs: a sidearm, a spread gun, a fast energy gun with glowing
  rounds, a blast launcher and a long-range precision gun. The maps' nine common weapon spots each hand out the
  nearest of the five.
- Stand-in players to shoot at until bots arrive: idle players with health at other spawn spots, on the same
  player code bots will use.
- The sidearm never runs out, so steering by recoil is always there. Every other gun uses the maps' ammo pickups.
- Pickups are our own glowing, colour-coded shapes, and there's no gun on screen yet.

Not asked, so my calls, each easy to change: your own blasts hurt you at half strength and fall damage is off
(both panel settings, to be tuned by hand); armour soaks part of each hit; you carry every gun you pick up;
power-ups wait.

Counted across the 354 deathmatch maps. Nine weapon spots are common, from rocket launcher (311 maps) down to BFG
(89), and another 21 kinds from other games' add-ons turn up in 3 maps or fewer. About 8,700 ammo pickups, 5,000
health and 2,900 armour are placed. 5 maps have no weapon spots at all, and 34 have only one kind. Quad is in 158
maps. `content/sound/weapons`, `items` and `player` hold placeholder sounds for all of it. The only weapon and item
models are in the high-res pack: 45 remakes of Quake 2's, named `.md2` but MD3 inside, so they'd need a reader of
their own and replacing before shipping. That's why pickups are our own shapes.

Split into three sessions. 5a builds health, damage, the stand-ins, the five guns, their lights and sounds and a
plain HUD, and gets tuned by hand. Then 5b (pickups) and 5c (map things that need damage) run side by side in
worktrees, since both only need 5a's health and damage and touch different files.

## 2026-12-07: milestone 5 widened to ten guns

Matthew changed the plan the day after it was made: a gun for every one of the nine weapon spots the maps place,
plus the sidearm, so ten, and he's fine with it taking more sessions. He left how closely each should match its
original to me. The maps were built around those nine kinds, so each spot now hands out the kind its author
meant, where five guns would have made three different spots hand out the same one.

He pointed out that Quake 2's game code is public. It is, under the GPL, which means copying any of it would put
our whole game under the GPL. So the rule stays as it was for map objects: write each gun from how it behaves in
play, never from that code. Names, look and numbers are ours. Two guns need names of our own, because the
originals' belong to another game: the rapid energy gun (working name "pulse gun") and the huge energy blast
("big blast"). The other names are ordinary words for ordinary guns.

My calls, not asked: the sidearm fires a slow glowing bolt, not an instant hit; grenades thrown by hand are left
out, so grenade pickups only feed the launcher.

Now four sessions. 5a: health, stand-ins, the HUD and the five instant-hit guns (shotgun, double shotgun,
machine gun, chaingun, slug gun). It also declares all ten guns and the six kinds of ammo, so later sessions
share one list. Then 5b (the five guns whose rounds fly: sidearm, pulse gun, grenade launcher, rocket launcher,
big blast, with blasts and their lights) beside 5c (pickups). Then 5d (map things that need damage), last
because breaking walls and barrels use 5b's blasts. The five-gun card for 5a was withdrawn and replaced.

## 2026-12-07: milestone 5a, step 1: health, dying, stand-ins and the HUD

5a is being built in four steps, each committed (Matthew asked for steps): 1 health, dying, stand-ins and the HUD;
2 the gun data and the shotgun; 3 the other four instant-hit guns and long shots along the map's tree; 4 sounds,
effects, and his hand test and tuning.

Asked Matthew one round first, and he took every recommendation:
- Dying: your view drops to the floor and the screen goes red. After a second, a click or a jump brings you back,
  at the spawn spot furthest from everyone else alive.
- Stand-ins: up to 4, at the free spawn spots nearest you, with a panel slider from 0 to 8. A killed one comes back
  by itself after 3 seconds at another free spot.
- Bodies are solid to each other, stand-ins included, as in shooters of that era.
- Hits on a stand-in: it flashes, cries out, and the damage floats up as a number, with a panel switch to hide the
  numbers. The flash and the cry are in; the numbers come with step 2, when something can hurt a stand-in.

How it works (all in Core, inside the 60-tick simulation):
- `PlayerState` has `Health` (100 to start), `Armour` (shown, but nothing gives or uses it until 5c), `Dead` (health
  at 0 or below), `DeadTicks`, the last look (`Yaw`, `Pitch`), a `Spawns` count with `SpawnYaw` that the game watches
  to jump the view, and last tick's attack and jump, so a press can be told from a hold.
- **The damage entry point is `Simulation.Hurt(int player, in Damage damage)`** (`SimpleFps.Core/Combat/Damage.cs`
  has `Damage` and `DamageCause`). A `Damage` says how much, which way it shoves and how hard, the cause, who did it,
  where it struck and with which gun. The shove lands whatever the amount, and on the dead too. Less than half a
  point hurts nothing. It's safe to call during a tick from anywhere that holds no copy of the player's state it
  means to write back: the tick now works on the players in place, not on copies. 5b's blasts and 5d's map objects
  should call it; for map objects, `MapObjects` will need a hook to it (it doesn't know the simulation). Armour soak
  (5c) and your own blasts at half strength (5b) belong inside it.
- `Simulation.Events` lists what happened to players since the tick began (hurt, died, spawned), as
  `Objects.Events` does for the map.
- The dead lie still, crouched, touching no triggers and solid to nobody, sliding only as they were thrown. Players
  past the commands given to `Tick` stand idle with their own facing, which is all a stand-in is: an ordinary player
  that bots can take over at milestone 6. Only the stand-in flag decides coming back by itself.
- `Simulation.SpawnSpots` (read by `SpawnSpot.Read` from the map's deathmatch spots, or its starts) is where players
  come back. `Respawn` takes a spot or picks one; R in the game now brings you back whole at your start spot.
- Bodies are solid through `BodyCollision`, which wraps the world players move in. A body you already overlap never
  blocks you, so two players who end up inside each other walk apart. With nobody else alive it hands back the
  world's trace untouched, which is why movement can't change for a lone player.
- Fall damage is a panel switch, off. Landing faster than 600 units a second (a drop of about 225) loses a point for
  every 20 units a second over, so a 1,000-unit drop costs about 33. My numbers, not asked.
- Sounds through `Simulation.Sounds`: pain from `player/male/pain25` to `pain100` by health left, at most every 0.7
  seconds, so a hail of pellets is one cry; `death1` to `death4`; `fall1` or `fall2` for a landing that hurts. A
  player's sounds follow them and use emitters of their own (below zero, one per channel), so a death cuts off a cry.
- The game draws every other player as a plain orange block the size of their body, with a dark band across the
  front of the head to show which way it faces, moved between ticks like the camera. Hurt, it flashes white; dead,
  it lies flat and dark. The HUD shows health (red at 25 or less) and armour at the bottom left, room for the gun at
  the bottom right, a small crosshair, and the red wash and "Click or jump to come back" when you die.

Checked:
- 20 new tests in `HealthTests`: hurting and shoving, half points, pain spaced out, dying, the dead ignoring commands
  but sliding, coming back only after the wait and only on a fresh press, the furthest spot, stand-ins taking the
  nearest free spots and coming back by themselves elsewhere, the slider's limits, solid bodies, standing on someone,
  walking apart from an overlap, the dead being solid to nobody, a far-off body changing nothing, fall damage off and
  on, and spawn spots read from a map.
- Headless smoke tests end exactly where they did on master: `ringbase` speed 209 at <140.03125, 693.5033,
  -65.69096>, `redpen` speed 103 at <1564.2627, -2463.7998, -375.96875>, `q2pduel1` speed 209 at <-249.76724,
  -487.52664, 480.86456>, `rene09` speed 103 at <533.61646, 827.96875, -240.30211>. Each placed 4 stand-ins.

Not checked: nobody has seen the stand-ins, the HUD or the death screen yet, not even in a picture. The test gun is
still on left mouse and hurts nobody, so the only way to die by hand is a fall with fall damage on.

Matthew's first look, the same day: on `rene09` a stand-in shows as the orange block with its dark band, and
the HUD's health, armour and crosshair show. Bumping into one, standing on one and dying are still to be looked at.

## 2026-12-07: milestone 5a, step 2: the gun data and the shotgun

Built in a fresh session (`claude/5a-guns-a65c7f`, on top of step 1). Asked Matthew one round first, and he took
every recommendation:
- Pellets scatter randomly each shot, inside a tight oval, bunched towards the middle, from the simulation's own
  seeded dice.
- Recoil goes straight back along your aim, so shooting the floor mid-air lifts you and shooting up pushes you down.
- Changing guns waits for the last shot to recover, then the new gun takes a quarter second to come up, greyed on
  the HUD meanwhile. So two slow guns can't be fired back to back.
- One damage number a shot: a shotgun blast shows as one "48", not twelve "4"s.

My calls, not asked: number keys follow the era's layout (1 sidearm, 2 shotgun, 3 double shotgun, 4 machine gun,
5 chaingun, 6 grenade launcher, 7 rocket launcher, 8 pulse gun, 9 slug gun, 0 big blast), and wheel up goes up
them. Running dry clicks and brings up the next gun up the keys with ammo; with none, it clicks every half second
while held. Shots hit the dead too, so bodies get knocked about, with no damage. You come back holding the
lowest-numbered gun with full ammo. Ammo doesn't count down with endless ammo on, and the HUD says "endless".
No falloff with distance: a shotgun weakens at range only because its pellets spread.

How it works:
- **The arsenal file** is `SimpleFps.Core/Weapons/arsenal.json`, built into Core, read by `Arsenal.Load()`. It
  declares the six kinds of ammo (each with its map spot, most carried, starting and pickup amounts) and all ten
  guns (slot, map spot, ammo and rounds a shot, ammo on pickup, behaviour, and numbers). A gun with `"ready":
  false` is declared only: nobody holds it. Each session building a gun sets it ready. Unknown keys in the file
  are refused, so a typo can't hide. The panel's numbers are saved to `user://guns.json` (`TuningToJson`,
  `ApplyTuning`), so the file stays the defaults; step 4 copies Matthew's tuned numbers into it.
- **Where a new gun behaviour plugs in** (5b): `Simulation.Fire` in `SimpleFps.Core/Movement/Simulation.Guns.cs`
  switches on `Gun.Behaviour` (`Instant` now; `Bolt`, `Grenade`, `Rocket` and `Ball` are declared for 5b). Add a
  case that starts the round, set the gun ready in the file, and everything else is shared: the trigger and rate,
  ammo, changing guns, the kick (`PlayerMove.AddKick` along `-cmd.Look`, up to `RecoilTopSpeed`), and the `Fired`
  event. Hurt anyone through `Simulation.Hurt` with the gun's `Index` in `Damage.Gun`. New numbers a behaviour
  needs go on `Gun` (the file refuses keys `Gun` doesn't have), and panel sliders for them in `GunTunable.All`.
- **A player's arms** are on `PlayerState`: `Gun`, `NextGun`, `GunReady` (ticks until it can fire, fractions
  carried so a rate of 24 a second is exactly 24), `RaiseTicks`, `GunsHeld` (a bit a gun) and `Ammo` (an inline
  array, so the state stays a plain value), plus `HoldFire`, which keeps the click that brought you back from
  firing until it's let go. `MoveCommand` has `Pick` (number key, 0 for none) and `Cycle` (wheel).
- **Instant hits** trace from the eye: the world and its moving things (`Simulation.ShotSolid`: solid and glass,
  not player clip or water), then every body but the shooter's as a box. Each pellet stops at the nearest. Every
  target is hurt once for the whole shot with each pellet's damage and push added up, shoved along the average
  of the lines that hit it. `Simulation.Shots` lists every line traced this tick (`ShotLine`: from, to, who or
  what it hit, the surface), ready for step 4's tracers and hit marks. `GameEvent` has `Fired` and `Empty` (a
  click), and `Gun` on every event.
- **The game**: number keys and the wheel in `LocalPlayer`; the HUD's ammo (large) and gun name at the bottom
  right, red when there's not enough for a shot; `DamageNumbers` floats each hit up from where it struck, the same
  size on screen at any distance and seen through walls, red for the killing shot, hidden by "Show damage numbers"
  on the panel (`PlayerOptions.DamageNumbers`, the player's own). The panel has "Endless ammo" and each built gun's
  damage a hit, pellets, spread both ways, shots a second, kick and push. The test gun is gone: its two settings,
  `AttackCooldown` and `FireTestGun`. An old `tuning.json` that still has them loads fine.

Starting numbers, mine, for Matthew to tune: shotgun 12 pellets of 4 damage, spread 4 degrees sideways and 3 up
or down, one shot a second, kick 90, push 12 a pellet. Ammo: shells 100, bullets 200, grenades 50, rockets 50,
cells 200, slugs 50, all also the starting amounts. The other nine guns have numbers too, declared, not used yet.

Checked:
- 36 new tests in `GunTests`: all ten guns and six kinds load, each of the nine map weapon spots names exactly one
  gun, 5b's guns aren't ready, every ready gun fires, bad arsenal files are refused, the panel's numbers save and
  come back, spawning armed, a number key's quarter second, a change waiting for the shot to recover, the wheel
  going round (stepping over guns not built or out of ammo), calling off a change, the rate held, a rate of 2.5
  ticks averaging out exactly, a rested gun banking nothing, ammo running out and clicking, running dry bringing
  up the next gun, endless ammo, the respawn click not firing, coming back refilled, a blast hurting once and
  shoving, pellets inside the oval and bunched to the middle, the same shots from the same commands, walls
  stopping shots, a body shielding one behind, the dead knocked about, the kick straight back, shooting down
  lifting you, and the recoil top speed. The two recoil tests that used the test gun use the shotgun now.
  485 tests pass, and the build has no warnings.
- Headless smoke tests end exactly where they did on master: `ringbase` speed 209 at <140.03125, 693.5033,
  -65.69096>, `redpen` speed 103 at <1564.2627, -2463.7998, -375.96875>, `q2pduel1` speed 209 at <-249.76724,
  -487.52664, 480.86456>, `rene09` speed 103 at <533.61646, 827.96875, -240.30211>. Each also fires the shotgun
  from its first spawn in a simulation of its own: all 12 pellets end at a wall on every map. That tick took 2 to
  6 ms, the box search over long lines that step 3 replaces.
- Hopping backwards holding the trigger on a flat floor, the shotgun adds 90 a second: 180 after 2 s, 360 after
  4 s, the 700 top speed after 8 s.

Not checked: nobody has seen any of it, not even in a picture: the damage numbers, the HUD's gun and ammo, the
panel's new rows, or how a shotgun blast feels. No sounds yet (step 4).

## 2026-12-07: milestone 5a, step 3: the other four guns, and shots along the tree

Matthew tried step 2 on rene09 first: the shotgun killed a stand-in, the damage numbers show fine and the shove
feels good. He likes the damage numbers a lot, the kind of feedback he wished the old game had. Not looked at:
changing guns, running dry, the panel's rows or the kick.

Asked one round, and he took every recommendation:
- Kick is a push only: your aim stays where you put it, with no climb.
- The chaingun fires at once on the trigger and speeds up from there, rather than spinning before its first shot.
- The slug gun hurts everyone in its line just as hard: full damage to each.

My calls, not asked, all on the panel for Matthew to tune:
- Double shotgun: 20 pellets of 6, straying up to 8 degrees sideways and 3.5 up or down, 0.9 shots a second, two
  shells a shot, kick 220, push 12 a pellet. On one shell it won't fire: it clicks and brings up the next gun with
  ammo, which is the shotgun.
- Machine gun: 8 a bullet, 2 degrees each way, 10 a second, kick 25, push 20.
- Chaingun: 6 a bullet, 3 degrees each way, from 8 shots a second up to 30 over a second of holding the trigger,
  back down over half a second when let go. Changing gun stops it dead. Kick 10, push 15.
- Slug gun: 100, through everyone up to the first wall, door or glass, one every 1.5 seconds, kick 250, push 400.
  Slugs don't go through walls.

How it works:
- **Spinning** is three numbers on `Gun`: `SpinFrom` (shots a second from rest; 0 means it doesn't spin),
  `SpinUpSeconds` and `SpinDownSeconds`. `PlayerState.Spin` climbs from 0 to 1 while the trigger is held with
  ammo, falls otherwise, and goes back to 0 on a change of gun. The rate runs from `SpinFrom` to `ShotsPerSecond`
  with it (`Gun.TicksBetweenShotsAt`). The panel shows all three for guns that spin.
- **Passing through** is `Gun.PassThrough`: the line goes on to the wall and tallies every body short of it, each
  hurt once with full damage; its `ShotLine` ends at the wall with `Target` -1.
- **Shots along the tree**: `ICollisionWorld.TraceLine` traces a line with no size (by default as a point
  `Trace`). `BspCollision.TraceLine` walks the tree along the line: at each node it keeps the part of the line on
  each side of the plane, with a unit's margin either way, visits the near side first, and stops once it has a hit
  nearer than what's left. Each leaf's brushes are clipped by the same code as every other trace. The old way
  gathered every leaf in the box round the whole line, thousands for a long diagonal shot. `MoverCollision.TraceLine`
  adds the doors, lifts and trains whose boxes the line crosses (`LineBox.Crosses`), where they are this tick.
  Line against box for bodies moved to `SimpleFps.Core/Collision/LineBox.cs`. 5b's rounds can use `TraceLine` for
  anything with no size; anything with size still sweeps with `Trace`.
- The smoke test fires each built gun once now, not only the one in hand.

Checked:
- 12 new tests in `GunKindTests`: all five instant-hit guns ready, the double shotgun's wide spread with two shells
  and one hard kick, it refusing to fire on one shell, the machine gun's ten a second and steady kick, the chaingun
  firing at once and spinning up to 30 a second, spinning down when let go, a bullet a shot, the slug gun's slow
  rate and hard kick, a slug going through three in line to the wall and hurting each as hard, shots stopping at a
  closed door and flying through it open, a lift hit where it is, and a train hit as it goes by.
- A whole-collection test: over 354 maps and 70,800 lines (three in four are 8192-unit shots from a spawn's eye,
  one in four short ones from anywhere near), walking the tree stops exactly where the old trace does, on the same
  face, in 77 ms against 1,412 ms. Like the whole-collection tests already there it runs over every map, the eight
  originals included: it only checks that two ways of tracing agree, and shapes nothing in the game.
- 498 tests pass, and neither build has warnings.
- Headless smoke tests end exactly where master does: `ringbase` speed 209 at <140.03125, 693.5033, -65.69096>,
  `redpen` speed 103 at <1564.2627, -2463.7998, -375.96875>, `q2pduel1` speed 209 at <-249.76724, -487.52664,
  480.86456>, `rene09` speed 103 at <533.61646, 827.96875, -240.30211>. Every pellet and bullet of all five guns
  ends at a wall on all four. A 20-pellet blast takes 0.08 to 0.14 ms and a bullet 0.02 to 0.07; the shotgun,
  fired first, still shows 2.5 to 3 ms, which is the code warming up on its first shot.
- Hopping backwards holding the trigger on a flat floor, recoil's 700 top speed: shotgun 180 after 2 s, top after
  8 s; double shotgun 440 after 2 s; machine gun 500, chaingun 490 and slug gun 500 after 2 s, all at the top by 4 s.
  So hopping away firing is an escape with every gun; the rapid ones may make it too easy (TODO, for step 4).

Not checked: nobody has seen or felt the four new guns, not even in a picture. The parts of step 2 Matthew didn't
look at are still unseen. No sounds, tracers or hit marks yet (step 4), so in play a machine gun shows only its
damage numbers.

## 2026-12-07: milestone 5a, step 4: sounds and what shots look like

Matthew tried step 3 on rene09: all the guns work, and the shotgun, double shotgun, chaingun and slug gun feel
good. He didn't find the machine gun. In the simulation the wheel and the 4 key both reach it, even with his
saved numbers. But endless ammo was off, and the machine gun shares bullets with the chaingun, which uses up all
200 in about 7 seconds of holding. After that both are passed over, because guns out of ammo are skipped. His
saved gun numbers had also moved a little (shotgun spread up or down 3 to 2.75, double shotgun 0.9 to 0.85 shots
a second, machine gun push 20 to 19, chaingun 30 to 30.6): the panel's sliders took the mouse wheel as the panel
scrolled under it.

Asked one round, and he took every recommendation:
- An empty gun is still passed over, but its number key clicks and the HUD says so: "Machine gun: no bullets".
- The four nudged numbers weren't on purpose: the wheel no longer moves the panel's sliders, and the four are
  back at their defaults in his `guns.json`.
- Tracers for bullets only. Shotgun pellets show only where they land, so blasts don't become a cloud of lines.
- A quiet tick only you hear when your shot hits someone, once a shot, with a panel switch.

My calls, not asked: the slug's beam is a plain straight line, pale blue-white, fading over 0.9 seconds and
widening as it goes. Puffs are dust-coloured on walls and red on bodies, a third of a second. Marks are dark
smudges about 5 units across. Up to 160 stay, fading out after 12 seconds, and none go on doors or lifts, where
they'd hang in the air once those moved. Shots into the sky leave nothing and make no sound. The muzzle light is
warm, lasts 0.07 seconds, reaches 260 units and casts no shadow. With no gun on screen, trails start 14 units
ahead of the eye, 5 right and 6 down, about where a gun would be. The sounds are placeholders from
`content/sound`: the shotgun `weapons/shotgf1b`, the double `weapons/sshotf1b`, the machine gun and chaingun one
of `weapons/machgf1b` to `5b` a shot, the chaingun's whir `weapons/chngnu1a` up and `chngnd1a` down, the slug gun
`weapons/railgf1a`, `world/ric1` to `3` where shots strike walls (quieter, at 0.6), `weapons/noammo` for the
click and `weapons/tink1` for the hit tick.

How it works:
- **Sounds** are in `arsenal.json`, per gun: `sounds` (one picked a shot by the simulation's dice when there are
  several), `wallSounds`, and a spinning gun's `spinUpSound` and `spinDownSound`. The simulation plays them through
  `Simulation.Sounds` from the shooter, each on its own channel (`SoundChannel.Gun`, `GunSpin`, and the new
  `Impact`), so a new sound cuts off the last on that channel and a chaingun's shots and strikes don't pile up.
  One strike sound a shot, where its first pellet met the world. `PlayerState.Spinning` notes whether the
  chaingun was spinning up, to play the whir as it starts and stops; changing gun mid-spin winds it down.
  `Arsenal.SoundFiles` lists them all for loading ahead with the map. 5b's guns add their own the same way.
- **The empty click** (`Arsenal.EmptySound`) and an `Empty` event come from the trigger on a dry gun and from a
  number key for a carried gun with no ammo. The HUD shows its note for 1.5 seconds on the local player's `Empty`.
- **The hit tick** is the game's, not the simulation's, since only the shooter hears it: `Main.TickOnHit` plays it
  through `WorldSounds.PlayHere`, unplaced, on a `Hurt` from your gun, and each cuts off the last, so a slug through
  three stand-ins is one tick. Switch: "Tick when your shot hits" (`PlayerOptions.HitSound`).
- **What shots look like** is `SimpleFps.Game/World/ShotEffects.cs`, run after each tick from `Simulation.Shots`
  and the `Fired` and `Hurt` events. Each gun's `trail` in `arsenal.json` (`none`, `tracer`, `beam`) says what it
  leaves in the air. 5b's flying rounds will draw themselves, but can light the muzzle the same way.
- The smoke test draws each gun's shot once, so the effects run without a window, and says how many marks and
  sounds it made.

Checked:
- 11 new tests in `GunSoundTests`: every ready gun has a sound and the trail asked for, every gun sound is in the
  content folder, a shot's sound comes from the shooter on the gun channel, the machine gun picks among its five,
  the chaingun whirs up once when pulled and down once when let go, changing gun mid-spin winds it down, a wall
  makes one strike sound where it was hit, the sky and open air none, a number key for an empty gun clicks and
  leaves the gun in hand (the wheel passing over without a word), running dry clicks, and no two players or
  channels share an emitter.
- 509 tests pass, and neither build has warnings. Headless smoke tests end exactly where master does on `ringbase`, `redpen`, `q2pduel1`
  and `rene09` (the same four positions as step 3). Every gun's shot on each draws a mark for each line that hit a
  wall, and makes its sounds: shot and strike, and the chaingun's whir. 42 sounds load on rene09, none refused.

Not checked: nobody has seen the tracers, beam, puffs, marks or muzzle light, or heard any of the sounds, not even
in a picture. Whether the marks show on every map's walls (they're decals, drawn over the map's own shader) is
unseen. Matthew's hand tuning is next, and his numbers then become the defaults in `arsenal.json`.

## 2026-12-07: milestone 5a done

Matthew tried step 4 on rene09 and was delighted with it. He kept every number as it is ("the defaults were
great"), so `arsenal.json`'s numbers stand as 5a's defaults and recoil's top speed stays 700. His `guns.json` holds
the same numbers. He also floated an idea for after online play is stable: tuning by vote, where everyone sets
the panel as they'd like and can see the average of the votes already made (TODO, Later).

5a is on `claude/5a-guns-a65c7f`, not merged or pushed: steps 1 to 4 from `9a9fbec` to this entry. 5b plugs new
gun behaviours in at `Simulation.Fire` (the step 2 entry says how) and gives them sounds and a `trail` in
`arsenal.json` (the step 4 entry). 5c's pickups hand out guns through `PlayerState.GunsHeld` and ammo through
`PlayerState.Ammo`, with each gun's and ammo kind's map spot and pickup amount already in the file.

Still not checked: whether the wall marks show on maps other than rene09, dying from a fall (step 1), and how any
of it holds up with more than one real player.

## 2026-12-07: pushing through someone, kept

Still on rene09, Matthew found he could get through a stand-in, pushed a little aside. Dead centre, they stop
you. In the simulation two things do it. Walking into someone off-centre, the corner slide eases you round them.
And pressing into them squeezes you to 24 wide; ease off and you spring back to 32 a little inside them, because
the spring-back's room check starts inside their body and a body you're already inside never blocks you. Push
again and you go straight through. He'd found that too ("you have to push forwards again to pass through") and
likes it as a mechanic, so it stays. `HealthTests.PressingIntoSomeoneThenPushingAgainTakesYouThrough` pins it,
and `BodyCollision` and PLAN.md's movement notes say why, so nobody fixes it by mistake.

## 2026-12-07: crushing, settled for 5d

Matthew noticed that blocking a lift makes it reverse, where the original crushed you. He likes ours better, as
more like real doors, which hurt you only when someone else makes them. Asked one question, and he took the
recommendation: in 5d, a door or lift moving on its own keeps backing off, but one a player set going (pressed its
button, or walked into its trigger) crushes whoever blocks it, and the kill is that player's. The map's own
crushers (trains, spinning things and crusher doors with damage set) hurt as already planned. He added that
someone only partly in the way takes only part of the damage, scaled by how much of their body is pressed on.
TODO's 5d list and PLAN.md's map objects row say so. Nothing built: it's 5d's.

## 2026-12-07: milestone 5a merged

Matthew asked for 5a on master. Master had one commit of its own since 5a began (the hand grenades note), so it
was merged into `claude/5a-guns-a65c7f` first, cleanly (PLAN.md and TODO.md only), and master then fast-forwarded
to it. 510 tests pass on the merged result, and the build has no warnings; nothing but those two files changed
from what was tested and smoke-run. Not pushed. 5b and 5c can start from master.

## 2026-12-07: milestone 5b planned

5b is built in its own worktree (`claude/5b-rounds-25d0b9`, from master `bb44426`), beside 5c's pickups. Asked
Matthew two short rounds, and he took every recommendation:
- Your own blasts hurt you at half strength and shove you fully, both panel settings. A jump with a rocket at your
  feet should cost roughly 30 to 40 health.
- The big blast's sight damage: when the ball bursts, everyone with a clear line to the burst within a long reach
  (about 1,000 units) is hurt too, less with distance, on top of the wide blast close by. Nothing happens while it
  flies.
- The big blast winds up: the trigger starts a charging hum and the ball leaves about 0.8 seconds later. Once
  started it can't be called off.
- Grenades go off 2.5 seconds after firing, or at once on touching any player but the shooter. Your own grenades
  pass through you, so you can drop one at your feet and jump off its blast.
- Rounds never take on the shooter's own speed, so aim stays predictable and hopping backwards while firing still
  sends rounds away at full speed.
- Three steps, each committed and tried by Matthew before the next: 1 flying rounds, the rocket launcher and
  blasts, so a blast jump can be tried first; 2 the sidearm, pulse gun and grenade launcher; 3 the big blast, then
  his tuning.

My calls, told to Matthew with the second round and not objected to: a blast reaches you only with a clear line
from it to some part of your body, so walls and closed doors shelter you, and doors, lifts and trains count where
they are that tick. Damage and shove both fall off in a straight line from full at the centre to nothing at the
edge, and the shove points from the blast to your middle, so a blast under your feet throws you up; blasts ignore
recoil's top speed. A round that strikes someone does its hit damage to them and its blast to everyone else in
reach, one damage number a blast a person. Your rounds pass through you; rounds into the sky vanish without going
off; rounds fly through water unchanged. Bolts fly straight with no gravity, the sidearm's slow and the pulse
gun's faster, and the pulse gun fires at a steady rate from the first shot. Each round carries a small light with
no shadow and each blast flashes a bigger one for a moment, in colours of our own. Once the sidearm is built it's
the gun in your hand at spawn, being slot 1; 5c makes it the only one.

## 2026-12-07: milestone 5b, step 1: flying rounds, the rocket launcher and blasts

How it works:
- **Rounds live in the simulation** (`SimpleFps.Core/Movement/Simulation.Rounds.cs`, with `Round`, `Impact` and
  `BlastFalloff` in `SimpleFps.Core/Weapons/Round.cs`). `Simulation.Fire` launches one for a flying gun: from the
  eye, along the aim, at the gun's `speed`. Every tick, after all the players have moved and before the map's
  objects do, each round flies on, a round fired this tick included. It stops at the nearest of the world and its
  moving things (`_shotWorld.TraceLine`, solid and glass, as instant hits) and every body but its shooter's (the
  dead too, as instant hits do). Into the sky it's simply gone; after 10 seconds of meeting nothing, too.
  `Simulation.Rounds` lists those in flight (each with an `Id` that counts up, so the game can follow one) and
  `Simulation.Impacts` where rounds stopped this tick, against what, and whether they went off. 5d's breakable
  walls and shootable doors can read `Impacts`.
- **Blasts**: a round with a `blastRadius` goes off where it stops. Whoever it struck takes the gun's `damage` and
  `push` along its line (cause `Gun`); everyone else whose middle is within reach takes `blastDamage` and
  `blastPush` times the share left at that distance (`BlastFalloff.Share`: 1 at the centre down to 0 at the edge),
  shoved straight from the blast to their middle, cause `Blast`. Only if the blast has a clear line to the body's
  middle or one of its corners, looked for from 1 unit off the surface it went off against. The shooter is
  included, and `Simulation.Hurt` scales their own blasts by `MoveSettings.SelfBlastHurt` (0.5) and
  `SelfBlastShove` (1), on the panel under Guns. Blasts aren't held to recoil's top speed.
- **Sounds**: each gun's `flySound` loops from its round while it flies, on a loop taken from the map's sound
  loops and given back for the next round when it stops; `blastSounds` play where it goes off. The hit tick now
  ticks for blasts as well as shots.
- **New numbers on `Gun`**, each with a panel row for guns that use it: `speed`, `blastDamage`, `blastRadius`,
  `blastPush`. And `roundLight` and `blastLight` (colour, reach up to 600, and a blast's flash length), which the
  file checks. A flying gun marked ready with no speed is refused.
- **Saved gun numbers**: `user://guns.json` now keeps only the numbers moved from their defaults (the TODO item
  from 5a). It used to save every number of every gun, and Matthew's held the rocket's old declared `push` of 0,
  which would have hidden the new default. Every number in his file matched master's defaults, so it was trimmed
  to `{}`, losing nothing; a copy of the old one is in my scratchpad, not the repo.
- **What it looks like** (`SimpleFps.Game/World/RoundEffects.cs`, my look, not asked): a rocket is a short
  glowing capsule with a warm light, trailing grey smoke puffs, drawn leaving from where a gun at the hip would be
  and closing onto its true line within a tenth of a second. A blast is a fiery ball growing to about half its
  reach and fading over 0.4 seconds, a bright flash of light that fades over 0.45, and a dark scorch about 44 units
  across on the wall, fading after 20 seconds (none on doors, lifts or the sky). No light casts a shadow.

The rocket launcher's starting numbers, mine, for Matthew to tune: speed 800, a direct hit 100 with a push of
400, a blast of 100 at the centre reaching 150 with a push of 650, 1.25 shots a second, kick 80 (unchanged).
Sounds: `weapons/rocklf1a` to fire, `weapons/rockfly` while it flies, `weapons/rocklx1a` where it goes off. On a
flat floor: a plain jump rises 43 units; jumping and firing at your feet in the same tick rises about 297 for 35
health; firing at your feet standing still rises 170 for 41; running, then jumping and firing 60 degrees down
behind you, reaches 767 units a second for 28.

Checked:
- 21 new tests in `RoundTests`: the rocket launcher's data, a rocket flying straight at its own speed whatever the
  shooter's, going off at a wall with its sound and its loop stopping (and the next rocket reusing the loop), a
  direct hit taking the hit and the one beside taking the blast, the falloff's numbers, blasts hurting and shoving
  less with distance and not at all out of reach, walls sheltering bodies, a body seen over a low wall still hurt
  and over a tall one not, your own blast at half (and at the panel's other shares) with the shove past recoil's
  top speed, a blast jump rising more than four times a jump for 20 to 50 health, your rounds passing through you
  but hitting the dead, the sky taking a round with no blast, rounds timing out, a closed door stopping a rocket and
  sheltering whoever is behind it, the same rounds from the same commands, every flying gun's lights, and bad
  lights or a missing speed refused. One more in `GunTests`: only numbers moved from their defaults are saved.
- 532 tests pass, and neither build has warnings.
- Headless smoke tests end exactly where master does: `ringbase` speed 209 at <140.03125, 693.5033, -65.69096>,
  `redpen` speed 103 at <1564.2627, -2463.7998, -375.96875>, `q2pduel1` speed 209 at <-249.76724, -487.52664,
  480.86456>, `rene09` speed 103 at <533.61646, 827.96875, -240.30211>. Each also fires a rocket from its first
  spawn, which flies to a wall (16 to 102 ticks), goes off, and draws one blast and one scorch.

Not checked: nobody has seen a rocket, its smoke, a blast, its light or a scorch, or heard the rocket's sounds, not
even in a picture. A blast jump has only been run in the tests and a probe, never felt.

## 2026-12-07: milestone 5b, step 2: the sidearm, pulse gun and grenade launcher

Matthew tried step 1 on `rene09` first (a window from this worktree) and said it was good, so step 2 went ahead.

How it works:
- **Bolts** (the sidearm and the pulse gun) fly as rockets do, straight from the eye at their gun's `speed` with no
  fall, stopping at walls, doors, lifts, trains and bodies, but don't blast: whoever a bolt strikes takes the gun's
  `damage` and `push`, and a bolt that strikes the world plays its gun's `wallSounds` there. The sidearm (slot 1)
  never runs out and is now the gun in your hand at spawn, being the lowest slot; you still spawn carrying every
  built gun until 5c. The pulse gun fires at a steady rate from the first shot and whirs as the trigger goes down
  and up: a gun with `spinUpSound` and `spinDownSound` but no `spinFrom` makes the chaingun's sounds without
  changing its rate (`Gun.Whirs`).
- **Grenades** (`Simulation.Tumble`, in `Simulation.Rounds.cs`): a box 3 units each way from its middle, leaving the
  eye at `speed` along the aim plus `lob` straight up, falling at the world's gravity. Off a wall or floor it comes
  back at `bounce` (0.5) of its speed into the surface and keeps 0.8 of its speed along it; coming back off a floor
  slower than 40 it stops bouncing and rolls, slowing by 600 a second each second, to rest. It goes off when its
  `fuse` (2.5 seconds) runs out, scorching the floor if it lies on one, or at once on touching anyone living but its
  shooter, who takes the gun's `damage` and `push` while the blast takes everyone else. It passes through its
  shooter and the dead, and into the sky it's gone. Something moving into it (a lift rising under it) lifts it
  clear by up to 16 units, so it rides lifts; with no room above (a train running into it), it's crushed and goes
  off. Bounces louder than 60 play its `wallSounds`.
- **New numbers on `Gun`**, panel rows for grenades only: `lob`, `fuse` (never below 0.1 from the panel) and
  `bounce` (0 to 1). A ready grenade gun with no fuse, or a bounce out of 0 to 1, is refused.
- **What they look like** (`RoundEffects.cs`, my look, not asked): a bolt is a short glowing streak in its light's
  colour, pale cyan for the sidearm and violet for the pulse gun, sparking briefly with a little light where it
  stops. A grenade is a small dark ball with a dim orange light, trailing faint smoke while it flies fast; its
  blast is the rocket's.

Starting numbers, mine, for Matthew to tune (damage, rate and kick are the 5a placeholders):
- Sidearm: bolt speed 900, damage 15, push 30, 2 a second, kick 30. Sounds `weapons/blastf1a` to fire,
  `weapons/lashit` where a bolt strikes.
- Pulse gun: bolt speed 1300, damage 15, push 20, 10 a second, a cell a shot, kick 15. Sounds `weapons/hyprbf1a`
  to fire, `weapons/hyprbu1a` and `weapons/hyprbd1a` as the trigger goes down and up, `weapons/lashit` where a bolt
  strikes.
- Grenade launcher: speed 600, lob 200, fuse 2.5, bounce 0.5; touching someone 120 with a push of 300; a blast of
  100 at the centre reaching 160 with a push of 600; 1 a second, kick 60. Sounds `weapons/grenlf1a` to fire,
  `weapons/grenlb1b` as it bounces, `weapons/grenlx1a` where it goes off.

Ten 5a tests took for granted that you spawn holding the shotgun; they now pick it first.

Checked:
- 14 new tests, in `RoundTests.BoltsAndGrenades.cs`: the sidearm in your hand at spawn, firing for ten seconds
  without ever clicking empty; a bolt flying straight at its own speed with no fall to a wall, with its sound; a
  bolt hitting someone for its damage and push, with no blast; the pulse gun's faster bolts at a steady rate from
  the first shot, a cell each, whirring up then down; a grenade lobbing up then falling at its own speed while the
  shooter runs; bouncing off the floor at its bounce share, with its sound, then rolling to rest; going off when the
  fuse runs out, scorching the floor; going off at once on touching someone, who takes its hit and not its blast;
  dropped at your feet, passing through you and throwing you up at half hurt; passing through the dead; into the
  sky; riding a lift down and back up; crushed by a train; and the panel's grenade rows. The same-commands test now
  runs the pulse gun and grenade launcher too, and two more bad files are refused: 18 more cases in all. With
  grenades made to hit the
  dead, or crushed instead of lifted, their tests fail.
- 550 tests pass, and neither build has warnings.
- Headless smoke tests end exactly where master does on all four maps (`ringbase` speed 209 at <140.03125,
  693.5033, -65.69096>, `redpen` 103 at <1564.2627, -2463.7998, -375.96875>, `q2pduel1` 209 at <-249.76724,
  -487.52664, 480.86456>, `rene09` 103 at <533.61646, 827.96875, -240.30211>). On each, the sidearm's and pulse
  gun's bolts fly to a wall and spark, and the grenade goes off at 150 ticks with one blast and one scorch (on
  `rene09` it bounced back off a wall and rolled to rest 28 units from where it was fired).

Not checked: nobody has seen a bolt, its spark, a grenade or its smoke, or heard the new sounds, not even in a
picture; nobody has felt the pulse gun's rate or the grenades' bounce by hand.

## 2026-12-07: milestone 5b, Matthew tried step 2

Matthew tried step 2 on `rene09` (a window from this worktree). The only thing he wanted changed was the pulse
gun's bolts: yellow with a green tint, as such guns usually are, instead of violet. Its `roundLight` colour in
`arsenal.json` went from [0.75, 0.45, 1.0] to [0.85, 1.0, 0.2]; the bolt is drawn in that colour lightened a
little towards white, so the bolt, its light and its spark all change together. The sidearm stays pale cyan.

Checked: 550 tests pass, neither build has warnings, and the `rene09` smoke test still ends at speed 103 at
<533.61646, 827.96875, -240.30211> with the pulse gun's bolt sparking at a wall (a colour can't move anything,
so the other three maps weren't run again).

Not checked: nobody has seen the new colour yet.

## 2026-12-07: milestone 5b, step 3: the big blast

Matthew described how the big blast should play before step 3 began: its ball flies about as fast as you run
plus a little, so up close you can't outrun it, though from far off you might get space or something solid
between you; while it flies, it reaches out with little green lines to anyone in the same room and sucks their
health, about four seconds in a room with one being death; and after two seconds in its room, the flash as it
bursts is a sure death. A direct hit can be lived through only somewhere around 199 health with full armour and
power armour at once, and even then you don't walk away feeling healthy. One short round of questions settled
the rest (my recommendation each time): the ball flies at 400 (you run at 300); the drain reaches 500 and takes
25 health a second however near; the drain and the flash spare the shooter. The flash question went unanswered
when he wrote about armour, so I took my recommendation, which fits "two seconds in its room is death": 100 at
the burst, falling to nothing at 1,000.

How it works:
- **The wind-up** (`Simulation.Guns.cs`): a gun with a `windUp` (0.8 seconds, 48 ticks) pays its ammo and
  plays its sound as the trigger goes, but its shot goes by itself once wound up, along wherever its shooter
  aims by then, kicking them back and lighting the muzzle only then. It can't be called off: letting go, turning
  and asking for another gun change nothing, and neither another shot nor a gun change can start until it has
  gone. A shooter who dies winding up loses the shot (the wind-up remembers which life it belongs to). The
  wind-ups are kept by the simulation, not in `PlayerState`, which 5c is changing.
- **The ball** flies as rockets and bolts do, straight at its `speed`, stopping at walls, doors, lifts, trains and
  bodies (the dead too), gone into the sky. Every tick it reaches out to everyone living but its shooter whom it
  can see within its `drainReach`, with the same clear-line test as blasts (a body's middle, or else a corner),
  and five times a second bites a fifth of its `drain` a second out of each (5 at a time, each its own damage
  number, no shove). The simulation hands the game each reach as a `Tendril` to draw.
- **The burst**: whoever the ball struck takes its `damage` (200) and nothing else; everyone else in reach takes
  its blast, the shooter at half as with every blast; then its flash hurts everyone living it can see from the
  burst but its shooter and whoever it struck, `flashDamage` at the burst falling in a straight line to nothing
  at `flashReach`, without a shove. Two new damage causes, `Drain` and `Flash`; the flash plays the hit sound for
  its shooter as hits and blasts do, but the drain's bites don't (five clicks a second felt like too many; my
  call).
- **New numbers on `Gun`**, panel rows for guns that have them: `windUp`, `drain`, `drainReach`, `flashDamage`,
  `flashReach`. Any of them below nothing is refused.
- **What it looks like** (`RoundEffects.cs`, green because Matthew said green; the shapes are mine): a soft green
  glow ten units across round a paler core, swelling and shrinking a little as it flies, with its light. A thin
  green line crackles from the ball to everyone it's draining, its middle knocked off the straight and its width
  flickering each frame. As it bursts, a thicker line to everyone its flash struck fades over a third of a
  second, and its blast is the rocket's, pale green, with a bigger flash.

Starting numbers (the drain, flash and speed are Matthew's; the rest are mine, for him to tune): wind-up 0.8
seconds; speed 400; a direct hit 200 with a push of 400; drain 25 a second within 500; flash 100 at the burst to
nothing at 1,000; blast 150 at the centre reaching 300 with a push of 500; one shot every two seconds, 50 cells a
shot (you spawn with 200, so four shots), kick 200. Sounds `weapons/bfg__f1y` as it winds up, `weapons/bfg__l1a`
looping from the ball, `weapons/bfg__x1b` where it bursts.

Checked:
- 11 new tests, in `RoundTests.BigBlast.cs`: the wind-up paid and heard at once, nothing going and no kick until
  48 ticks later, then the ball going along the aim turned to meanwhile; no calling it off by changing gun, and
  no second wind-up even at a fast rate; dying winding up loses the shot, even after coming back; the ball flying
  straight at its speed, between 1.1 and 1.5 times your run speed; the drain biting 5 five times a second from
  the one in reach and not the one out of reach or the shooter, with a tendril every tick; no drain through walls
  or on the dead; four seconds in reach killing from full health, alive on 5 the tick before; the flash hurting
  by distance, sparing the shooter, the one out of reach and the one behind a wall, with no shove; a direct hit
  taking the hit alone while the one beside takes the blast then the flash; your own burst hurting you by its
  blast alone at half; and the panel rows. The same-commands test now runs the big blast too (tendrils
  included), two more bad files are refused, `EveryReadyGunFires` waits out the wind-up, and the test that kept
  the big blast unready now checks all ten guns are ready. With the drain or flash made to take the shooter or
  the struck, or the trigger let through during a wind-up, their tests fail.
- 564 tests pass, and neither build has warnings.
- Headless smoke tests end exactly where master does on all four maps (`ringbase` speed 209 at <140.03125,
  693.5033, -65.69096>, `redpen` 103 at <1564.2627, -2463.7998, -375.96875>, `q2pduel1` 209 at <-249.76724,
  -487.52664, 480.86456>, `rene09` 103 at <533.61646, 827.96875, -240.30211>). On each, the big blast winds up 48
  ticks, then its ball flies to a wall (223 to 1,380 units away) and bursts with one blast and one scorch.

Not checked: nobody has seen the ball, its tendrils or its flash, or heard its sounds, not even in a picture. The
tendrils' drawing hasn't run at all, even headless, because the smoke test has nobody for the ball to drain.
Nobody has felt the wind-up or tried to outrun a ball by hand.

## 2026-12-08: milestone 5b, Matthew tried step 3

Matthew tried the big blast on `rene09` (two windows from this worktree, the second because he'd used all his
cells on close-up shots) and said it was all good, so his tuning pass began. Neither window's log shows an error.

Before it, his saved tuning held nothing for the guns (`user://guns.json` was `{}`), and his saved movement
settings dated from before step 1, so they had no self-blast shares and the code's defaults (half hurt, full
shove) were in force. The panel saves only as it closes (Tab), into the same `user://` folder that master's
build uses, since both are the project "Simple FPS".

## 2026-12-08: milestone 5b done: Matthew kept the starting numbers

Matthew's tuning window (`rene09`, from this worktree) closed with nothing changed: `user://guns.json` still
held `{}`, and his movement settings had the self-blast shares at their defaults (0.5 hurt, 1 shove). Asked
whether to keep the starting numbers as the defaults or tune again, he chose to keep them. So `arsenal.json` and
`MoveSettings` are unchanged, and 5b is finished: all ten guns are built, tried by hand and at the numbers he
wants. It lives on `claude/5b-rounds-25d0b9`, not pushed and not merged; the session that started this one
merges it into master when Matthew says so. 5c (pickups) is being built beside it on its own branch and touches
some of the same files (`Simulation.Guns.cs`, `PlayerState`, `Main.cs` and the docs), so the merge may need a
hand. Nobody recorded whether he tried a blast jump in particular.

## 2026-12-07: milestone 5c planned (pickups)

Started from master `bb44426` in its own worktree (`claude/5c-pickups-d60291`), beside 5b. Asked Matthew three short
rounds, and he took every recommendation:
- Respawn times by kind, as in that era: guns, ammo and health 30 s, armour 20 s, and the big health 20 s after its
  extra has worn off. All on the panel.
- One kind of armour. Each spot adds its amount (light 25, medium 50, heavy 100, shard 2) up to 200, and armour soaks
  two-thirds of every hit until it's gone.
- Small (+2) and big (+100) health can take you over 100, up to 200, and anything over 100 drains back a point a
  second. Normal (+10) and large (+25) stop at 100.
- The sidearm is what you spawn with, named in the data. 5b builds it beside this, so until it's ready here the
  lowest-numbered built gun stands in: the shotgun, with the 10 shells it brings when picked up.
- Our own shapes, one per kind, coloured by what they feed: guns are tall spinning diamonds in their ammo's colour
  (double shotgun and big blast bigger), ammo small boxes in the same colour, health green crosses sized by amount,
  armour silver hexagon plates. All glow softly and bob. Colours: shells orange, bullets yellow, grenades magenta,
  rockets red, cells cyan, slugs violet.
- A faint outline of the shape stays at a spot while its pickup is away. No countdown.
- Picking up shows a short line on the HUD ("Rocket launcher", "+25 health", "+10 shells") and a brief faint flash
  round the screen's edge in the pickup's colour, besides its sound.
- A gun you didn't carry comes up at once only if you're holding the sidearm (or its stand-in); otherwise it waits
  on its number key.
- Teams take turns among the pickups we build, so a big-health-and-quad spot always gives big health until
  power-ups exist.
- A gun you already carry gives its ammo and goes, unless your ammo for it is full, when it stays for someone else.
- Dropping your gun when you die waits for bots (milestone 6).

Counted across the 366 deathmatch maps (the 354 `.bsp` files plus the 12 overrides that play another's under their
own name): 21,256 pickups. Only 62 carry `team` (29 teams, 28 of them mixing kinds, mostly with power-ups), 46
`targetname`, 8 `target` (picking it up fires it: `q2lt1`'s grenade launcher sets off a lift) and 7 behaviour flags:
flag 1, appears when triggered, on 6 in `q2start` and a quad in `rene11`, none with a name, so they never appear,
as in the original; flag 2, can't be picked up, on one health in `q2start`. The skill flags (256, 512, 1024) mean
nothing in deathmatch. `count` on ammo (four in `q2dm7`) sets how much it gives. `wait` turns up on 10, which
nothing reads.

My calls, not asked: armour doesn't soak falls; stand-ins pick things up like anyone, as bots will; a spot whose
gun isn't built yet (5b's four, here) stays empty and is listed as not handled yet, and comes alive once its gun is
ready; the damage number shows what a hit took in all, health and armour together.

Steps, each committed and checked with Matthew before the next: 1, the simulation (the rules file, spots, taking,
coming back, teams, triggered pickups, spawning with the sidearm, armour soak, the drain over 100, tests); 2, what
you see and hear (shapes, outlines, HUD line and flash, sounds, the panel); 3, his hand test and tuning, and the
docs.

## 2026-12-07: milestone 5c step 1, pickups in the simulation

Nothing to see yet: this is the simulation side, with tests. Step 2 draws and plays it.
- `SimpleFps.Core/Pickups/pickups.json` (embedded, like the arsenal) holds what you spawn with (the sidearm), the
  seconds each kind takes to come back, the most health and armour, the drain, the soak, the sounds, and the eight
  health and armour kinds with their amounts. Ammo amounts stay in the arsenal (`pickup` on each ammo kind,
  `pickupAmmo` on each gun); `arsenal.json` itself is untouched, as 5b is editing it. `PickupRules` reads it, finds
  what a spot hands out, and lists every number for the panel (`Tunables`), saved and read back as a flat file the
  way the guns' numbers are, for step 2.
- Every `item_*`, `weapon_*` and `ammo_*` entity becomes a `Pickup` map object, sitting on the floor below where
  the map put it. They stay hidden and listed as not handled until a simulation stocks them (`Objects.Stock`, from
  its constructor), so map objects on their own behave as before. Stocking learns each one's kind, puts out one
  member of each team (picked by a random number of their own, so trains' fork choices are untouched), and
  reports flag-1 pickups with no name, which never appear, and keys nothing reads (`wait`, on 5 maps).
- Touching one gives what it holds, unless you can't use any of it (full of that ammo, health or armour), when it
  stays for someone else. Taking it reports a `PickedUp` map event with the HUD's line, plays its sound at the spot,
  fires its `target`, and starts its kind's countdown. The big health instead waits until its taker's extra has
  drained away (or they die or come back) before counting down. Coming back plays the respawn sound at the spot.
- You spawn with the sidearm, or while it isn't built, the shotgun standing in with 10 shells. A new gun comes up at
  once if you're holding the spawn gun; otherwise it waits on its key. Armour soaks two-thirds of every hit but
  falls, and the `Hurt` event's amount is what the hit took in all, so the damage numbers show health and armour
  together. Health over 100 drains a point a second.
- The panel's "Spawn with every gun" switch is in the rules (`SpawnWithEveryGun`, not saved in the defaults file):
  on, everyone spawns as in 5a, with every built gun and each ammo at its `start`. Gun tests use it.
- 45 new tests in `PickupTests`, and `PickupCollectionTests` stocks every deathmatch map: 347 of them (q2dm1 to q2dm8
  and the edits of them left out, as Matthew keeps them out of testing), 18,923 common pickups, every one
  recognised, all 23 common kinds seen. The rare ones (quad 167 maps' worth, pack 106, adrenaline 92 and on down to
  one-offs from mods) are counted in its output and left as they were.
- The smoke test now gives each gun before firing it, and says how many pickups are out and what the hop picked up.
  The hop ends exactly where master's does on all four maps. On redpen it runs over a grenades and a shells spot,
  and on q2pduel1 over a shells and a cells spot: picking them up doesn't move anyone.

All 556 tests pass and the build has no warnings. Not checked: nothing of this can be seen or heard yet, and no
one has played it.

## 2026-12-07: milestone 5c step 2, what you see and hear

Matthew said go on (2026-12-07).
- `PickupView` draws every pickup we build in our own shapes, built in code: guns are diamonds standing on their
  point, spinning, in their ammo's colour (double shotgun and big blast 1.3 times the size); ammo small boxes in the
  same colour; health green plus signs and armour silver hexagon plates, both turned to face you so they read from
  any side, and sized by how much they give (a shard or small health about half a heavy armour or big health). All
  are unlit, brighter at the edges, breathe gently, bob, and have a soft glow behind them added onto the scene.
  Away, a pickup leaves a faint still outline of its edges. Kinds we don't build aren't drawn.
- Picking up shows its line low in the middle of the HUD for 2.5 s (two within 0.3 s share it: "Shotgun, +10
  shells"), and a 0.4 s faint flash round the screen's edge in its colour. The log says `picked up: ...`.
- The pickup and respawn sounds load with the map's others and play at the spot.
- The panel has a Pickups section after the movement switches: "Spawn with every gun (testing, from your next
  spawn)", then every time, limit and amount, with Reset putting them back. Closing the panel saves them to
  `user://pickups.json`, read at start-up on top of the built-in numbers.
- Each map's log has a `pickups:` line: how many drawn and out, by kind, how many not built, and what you spawn with.

Smoke runs on ringbase, redpen, q2pduel1 and rene09 end where master's do, with every built pickup drawn (136,
80, 33, 44) and no sound refused. 556 tests pass, no warnings. Not checked: how any of it looks or sounds, since the
smoke test runs without a window; the shapes' faces, glow, outline and flash have only been compiled, not seen.

## 2026-12-07: 5c pictures

Matthew let me take windowed pictures (`--shot`) before his hand test, from spawns a scratch program picked for
the pickups in view. Every kind draws the right way out: on q2pduel1 a cyan cells box, and looking down at the
shells spot the spawn stands on (taken at once, "+10 shells" on the HUD), its faint orange outline; a green cross
on a teleporter pad; ringbase's double shotgun diamond, orange; on rene09 silver hexagons (shards small, the medium
armour bigger), crosses, magenta, red and yellow boxes and the machine gun's yellow diamond; on rene16 orange and
cyan boxes. Nothing needed changing. The soft glow behind each shows in dark places and barely against bright
walls. Not seen: the edge flash (gone before a picture is taken) and the spinning and bobbing (pictures are still).
q2pduel1's first two spawns stand on a pickup, so you take it as you arrive.

## 2026-12-07: 5c tried by hand

Matthew played `q264_1` (Agony): 20 pickups taken, ammo of every kind, armour up to 127, the machine gun and the
slug gun, with no errors in the log. "All feels great": every default is kept, so nothing moves into
`pickups.json` or the arsenal. TODO.md and PLAN.md say 5c is built.

Still not checked: armour soaking a hit in play (nothing shoots you yet; 5b's blasts or bots will), the big
health's drain and wait seen by hand, teams and triggered pickups in a real map (only in tests and the whole
collection's count: 16 team members and no named flag-1 pickup among the maps we test), and how 5c sits with
5b's sidearm and four guns, which aren't on this branch. Not merged, not pushed.

## 2026-12-08: milestones 5b and 5c merged

Matthew asked for both branches on master. `claude/5b-rounds-25d0b9` (f87f712) fast-forwarded onto master's
5a, then `claude/5c-pickups-d60291` (08cfdf2) merged on top. The game code combined by itself; three files
clashed. PLAN.md and this worklog each had both sessions' notes added in the same place, so both are kept.
The recoil test in MovementTests.cs had been fixed by both for the new spawning, differently; 5b's version
(keep asking for the shotgun until it's up) is kept. 5c's spawn rules now name the real sidearm, so everyone
spawns with it and the shotgun no longer stands in. That broke 36 of 5b's round tests, whose helper expected
every gun at spawn; it now turns on 5c's "Spawn with every gun" switch, as 5c's own gun tests do. TODO and the
spawn-gun note updated.
