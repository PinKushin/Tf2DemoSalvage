# Tf2DemoSalvage 0.1.0-beta.81

## Changes in 0.1.0-beta.81

- **New: the good moments of a demo are found for you (D300).** Under the list of demos stands a list of the open one's airshots, kill streaks, medic picks (with how full the ÜberCharge was), headshots, backstabs and big lives. Double-click one to go to five seconds before it, watching that player.
  Choose a kind or type a name to narrow it. See *Find the good moments* in the user guide, also for what it cannot tell.
- **First person no longer stalls and skips in a player's own recording (B1401).** In a modern match, 8.4% of the frames in motion stood still in TF2's own playback, and 0.2% do here; the aim skips a tenth as often. **The idea is
  [kindredtf](https://github.com/kindredtf/tf2-pov-demo-fix)'s**, who found that the recorder's place follows the count of their own commands, and whose tool fixes the demo file itself for TF2. Our fix of October missed it. `demo_retimeview 0` is TF2's exact camera.
- **Laggy SourceTV demos play smoothly, in TF2 too (B1405).** Some servers let SourceTV write only every eighth or sixteenth tick, and TF2 then plays eight ticks at once and nothing for an eighth of a second. The real time of each is in the demo, so the viewer spreads them out as it opens one. `File > Save mended copy`, or `-m` on the command line, writes a copy that plays smoothly in TF2 as well, if your TF2 can play the demo at all. Found with the laggy demos Beater gave.
- **A SourceTV demo broken by a pause plays to its end (B1404).** With the game paused and everybody typing, more is said than one packet has room for, and SourceTV loses what comes behind it: one tick, which everything after goes by. The viewer mends it as it opens the demo, and `File > Save mended copy` or the command line's `-m` writes it. Found in Beater's collection of broken demos.
- **In a demo you recorded on your own server, rockets and other shots are where TF2 has them (B861).** TF2 smooths such a demo's shots over one tick instead of a tenth of a second, so ours flew behind. Practice and jump maps recorded alone are such demos; one recorded on someone else's server is not. Compared with TF2.
- **A Gas Passer leaves its cloud (B1396),** in the thrower's color, where the can bursts. Every version left it out. Compared with TF2.
- **A Soldier's banner stands on his back while it lasts (B1397),** the Buff Banner's, the Battalion's Backup's and the Concheror's. Every version left it out. Compared with TF2.
- **MONOCULUS's portals open (B1399),** the blue hole and the Bombinomicon that rises, turns its pages and looks at you, and Helltower's. Every version left them out or had the book stand still. Compared with TF2.
- **Heat haze no longer cuts holes in what is behind it (B1402).** The shimmer in many effects hid whatever was drawn after it. Every version since October had it. Compared with TF2 in one effect.
- **Dropped ducks trail, glow and quack, and a Halloween gift is shown only to whom it is for (B1400).** Compared with TF2.
- **At Halloween a soul flies from the dead to who killed them (B1395),** a white light with a violet trail, on every Halloween map. Every version left it out. Compared with TF2.
- **A zombie is not blown to pieces, and the Bombinomicon blows its wearer up (B1305),** a little over a second after they fall, as in TF2. Every version left both out. Compared with TF2.
- **The glow of a plasma kill is on the body (B1394).** For one in four it stood beside it, since beta.77. Compared with TF2.
- **An Engineer with a Pip-Boy has his green building menus (B1388),** and a Spy with a Diamondback of his own the count of his stored crits. Some numbers in the attributes of an item someone owns were read as billions, since September. The menus were compared with TF2; the rest follows its source.
- **The weapon in your hands is lit where it is (B1389).** It was lit by the light at the eye, so at the edge of a shadow it could stay pale where TF2's is dark. Compared with TF2.
- **An explosion inside a prop throws no embers out of it (B1390).** They stay where they were made, as in TF2. Compared with TF2. The same mend halves the moments in which the one who recorded was taken to stand still while he ran beside a prop.
- **Nothing sticks out above a Medic's ÜberCharge any more (B1391),** and the Vaccinator shows which resistance is chosen. The stray piece was that sign, half hidden. Every version with the meter had it. Compared with TF2.
- **A body on the ground as a demo starts is of the right class (B1392).** One whose player had come back as another class wore the old one. Compared with TF2.
- **The line under a player's name is there every time (B1385),** a Medic's "ÜberCharge: 47%" and what a building is at among them. Once it had been empty, for someone who has none, it stayed empty. Every version had it. Compared with TF2.
- **The name of a picked-up weapon, by the class picture, has its dark shadow (B1387).** The shadow was as light as the letters, which made them look bold. Every version had it. Compared with TF2.
- **The freeze-frame names who killed you, in sight or not (B1383).** For a killer you could not see, or a sentry whose engineer you could not see, it named nobody. So did a few other texts, such as the chat line for a found item and the team leaders' names in arena. Every version had it. Follows TF2's source; the fault was seen beside TF2 with a sentry.
- **The glow of some hits fades as its middle goes out of sight (B1382),** the Cow Mangler's, the Pomson's and the Manmelter's among them. Every version drew it whole. Follows TF2's own code; how the hits look was compared.
- **A weapon no longer takes on what its owner wears (B1380).** The attributes of a shield or a hat counted for the weapon in hand too, in how fast others reload and fire, and in the glow of a kill streak. Follows TF2's source; not compared.
- **The mist, glow and sparks of unusual weapons and taunts lie over them, not inside (B1381).** TF2 draws them a little nearer to the camera; every version drew them where they are, so the weapon hid most of them. Compared with TF2.
- **A weapon on the ground keeps its unusual effect, and a dropped medigun puffs as it loses its charge (B1379).** Every version left both out. The effect was compared with TF2; the puff follows its source.

## Changes in 0.1.0-beta.80

- **A Sniper's view zooms in as he scopes (D310),** seen from his eyes. The viewer's own default of 90 degrees held through the scope, as any number in `demo_fov_override` does in TF2; the default now lets the zoom show and is 90 otherwise. Put `demo_fov_override 90` in a config to have it as before, or 0 for TF2's default, the player's own view throughout.

- **Sea foam, surf and waterfalls are as faint as in TF2 (B1356).** On nine of TF2's maps, `zi_atoll`, `koth_krampus` and `cp_cargo` among them, foam painted on the ground was a hard white. Every version had it.
- **An Engineer's blueprint is where he points it (B1370, B1371),** with the ring that shows how far a sentry will reach. Every version left both out. Compared with TF2 for a sentry.
- **The figure of your class in the HUD moves, and holds each weapon as it is held (B1367).** It kept the pose of the first weapon it was drawn with, so an Engineer had his toolbox through his chest. Every version had it. Compared with TF2.
- **An Engineer's first metal is counted in green at the start of his demo (B1366),** as TF2 does.
- **Other players move as they shoot and reload (B1377).** Most shots, in every demo, and every reload and swing in demos of recent years left a player's body still. Compared with TF2. A reload is as fast as the weapon's own (B1378), which follows TF2's source and was not compared.
- **Water, fire and blinking lights move at a distance too (B1376).** An animated texture showed its first picture wherever it was drawn small or at a slant. Every version since August had it.
- **"CRITICAL HIT!!!" stands over a player a critical hit killed (B1374),** not only over one who lived. Compared with TF2.
- **A Medic is told who is hurt (B1372).** In a demo a Medic recorded, a teammate near him at three quarters of his health or less calls by himself: a sound, a red cross over him, and a sign with an arrow when he is out of sight. TF2 does so for everyone since December 2026; `hud_medicautocallers 0` turns it off. Compared with TF2.
- **A fully charged sniper rifle rings (B1372),** in a demo a Sniper recorded, as in TF2 since December 2026; `tf_sniper_fullcharge_bell 0` turns it off. Compared with TF2.
- **Shells fall from the gun with `demo_fov_override 0` (B1373).** With that setting, which follows the recorder's own view, they flew from the middle of the screen. Compared with TF2.
- **TF2's update of December 2026 (B1372).** Hit sounds and the marker of a Medic's target are on unless your config turns them off; a player's own color codes are gone from the chat; an unusual hat's height setting no longer moves its other effects, such as a pipe's smoke; a festive weapon's lights hang on the weapon in the HUD's class figure; the hat of a victim of Your Eternal Reward fades with the body, which casts no shadow; the Lollichop is the Pyro's new axe without Pyroland glasses; a disguised Spy's weapon is the one made for the class he is dressed as; and the kill icon of `koth_trainsawlaser`. The defaults were read in the running game; the rest follows TF2's source and was not compared.
- **A map's goal is in words (B1365).** At the start of a round on `cp_granary` and others the notice said "Granary_red_setup_goal" instead of "Capture all five Control Points to win the game!".
- **An Engineer's and a Spy's building panels stand under the bar while he is dead (B1368),** where the top of them was hidden behind it.
- **Foam on a shore is whole (B1364).** Foam and other marks a mapper laid flush on water or on a wall were cut through by it. Compared with TF2 on `zi_atoll`.
- **A locked control point counts down to the right second (B1355).** The count over it, and the announcer's, could be up to a second late. Every version had it. Compared with TF2.
- **Killed by a sentry, the freeze-frame shows the sentry (B1361).** The camera stood right on top of it, with its engineer behind you; now it stands off as TF2's does. Every version had it. Compared with TF2.
- **A second map opened in the same session is drawn by its own materials (B1362).** A few could be taken for decals, or fade, because the first map had one there. Found by reading the code, not seen in a picture.
- **The control points are hidden in the freeze-frame (B1360),** as in TF2. Every version showed them.
- **"X is carrying" begins with the first item (B1358).** Watching someone after your death, the card left out his first weapon, and was blank for eight seconds the first time. Compared with TF2.

## Changes in 0.1.0-beta.79

- **Speedometers in custom HUDs work (B1326).** Pictures that work something out from frame to frame, such as those of JumpHUD and of KNISH's speedometer, stood still or were missing. They move in a demo a player recorded, and after a jump show at once what playing there would. Compared with TF2 on a recording made for it: the same numbers in the same places and colors while running steadily; the numbers while the speed changes were not compared. HUD files that write `"#base"` in quotes are read whole now, too.
- **"SETUP" and "OVERTIME" come and go under the match clock as a demo plays (B1333).** So does "WAITING FOR PLAYERS". They only changed after a jump or as the clock itself changed, so "SETUP" stayed up into the round and overtime was not told of.
- **A capture's progress moves smoothly (B1336).** The control point's icon and the bar over it stood still and jumped every three seconds, and could begin nearly full with what the last capture had left. TF2 counts it down between the server's updates, and so does the viewer now.
- **Watching someone in first person shows his weapon's crosshair (B1339).** It was three sides of a small square whatever he held. As before it follows your own `crosshair` settings. Compared with TF2 for a Soldier's rocket launcher.
- **What the game tells you is heard at your ears (B1341).** The sounds of a domination, a revenge, a nemesis and a kill streak, and Mann vs. Machine's and arena's announcer, came from the middle of the map and were too quiet to hear in most places. No version had them right. Compared with TF2 for the announcer's warning of a capture, which is as loud in both now; the others were not compared one by one.
- **The announcer warns that a point is being taken (B1337).** TF2 plays it itself, so no demo carries it, and no version had it. In a demo a player recorded it is for the other team's captures; in a SourceTV demo for both teams'.
- **A Medic sees who calls for him from behind (B1342).** In a demo a Medic recorded, a sign round the middle of the screen with an arrow to whoever calls out of his sight, or over him through a wall, for five seconds or until he is healed. No version had it. Compared with TF2 on a recording made for it.
- **The announcer says "Overtime!" (B1334).** TF2 plays it itself, so no demo carries it, and no version had it.
- **A body that turns to gold or to ice, or is shocked, is heard (B1338).** They looked right and were silent in every version. It follows TF2's source and was not compared.
- **Bullets clang on Mann vs. Machine's robots and tanks (B1338).** They sounded as on a person in every version. It follows TF2's source and was not compared.
- **Halloween's bosses look as in TF2 (B1343).** Monoculus turns to whom he looks at and has his glow, the Horseless Headless Horsemann has burning eyes, his purple fire and heavy steps, and Merasmus his green light. No version had them. Compared with TF2 on recordings made for it.
- **A light over a warp of the air has no pieces missing (B1346).** Where an effect bends the picture behind it, a blast or a boss who vanishes, the glow at the same place could flicker with jagged holes, in every version. Compared with TF2.
- **Effects that TF2 shows through walls are whole (B1344).** The high five's bubble, a teleporter's glow and some glows of energy weapons were cut off by whatever stood before them, in every version. It follows TF2's materials and was not compared.
- **Halloween's bosses are announced (B1338).** TF2's own sound as the Horsemann, Monoculus or Merasmus comes, and as one is beaten or leaves, and in the chat who stunned or defeated Monoculus and how long a boss still stays. No version had it. It follows TF2's source and was not compared.
- **Bonus points show over what earned them (B1335).** Beta.77 said so of a demo a player recorded, but they never came.
- **Payload race shows both carts (B1354).** On `plr_hightower` and the other race maps there was one track with one team's cart; now there is one for each team, as in TF2. Special Delivery (`sd_doomsday`) no longer shows scores it does not have. Every version had both faults.
- **The kill feed is where TF2 has it (B1353).** It hung 21 pixels too low at 1280 by 720 in a player's own recording, and too high while watching someone. Every version had it.
- **A dropped intelligence has its ring (B1351).** Over a flag, a briefcase or a bottle that lies on the ground, the ring that empties until it goes home. No version had it, in any capture-the-flag demo.
- **Signs and stains that were missing on 20 of TF2's maps (B1352).** Arrows, posters, chalk and patches of dirt that a mapper had laid on invisible terrain: 24 on `pl_patagonia`, 14 on `cp_holyhell`, "FREE BEER!" on `pd_watergate`. No version had them.
- **Pass Time has its marks (B1349).** The ring round the ball, the shields of teammates behind walls, the yellow ring where a throw will land, the beams to whoever runs with the ball's carrier, and the ball's trail. No version had them. Compared with TF2 on a recording made for it; those at a goal, for an aimed pass and over a teammate who asks for the ball follow its source.
- **Player Destruction and Versus Saxton Hale have their panels (B1350).** The scores and the countdown of the one, the boss's health and the number still alive of the other come out of the map's own files, which the HUD never read. Compared with TF2.
- **Robot Destruction has its score bar (B1347).** The bar with both teams' points at the bottom of the screen was missing. Compared with TF2 on a recording made for it.
- **Robot Destruction's robots burn when badly hurt (B1348),** and have a health bar for whoever aims at them; the last ten seconds before a team wins are counted by beeps. No version had them. The fire and the beeps were compared with TF2; the bar follows its source.
- **Robot Destruction's score flashes as it changes, and its robots' pictures follow the robots (B1332).** The pictures were compared with TF2; the flash follows its source.
- **The dead are dim on the scoreboard (B1326, B1329).** The small pictures for class and ping of a dead player were as bright as those of the living, and the white line under "Name" and "Score" was missing. Compared with TF2.
- **What a stopwatch match asks as the sides change (B1309).** In a player's own recording, a card for fifteen seconds with what the other team did and what beats it. No version had it. Compared with TF2 on a match made for it: the defenders' card is the same to the pixel; the attackers' follows TF2's source and was not compared.
- **The chat stands where TF2 has it (B1330, B1331).** It was a line too high and held a line less, in every demo with TF2's own HUD; and a jump into a demo's first twelve seconds lost the lines from its very start. Compared with TF2.
- **Before a match: who is ready (B1309).** In a match demo a player recorded, the panel with both teams, whether they are ready and what wins the match, or a card for each player with his check mark, and the seconds until it begins; and the chat's line as a team says it is ready, with TF2's green for it and for earned achievements. No version had them. Compared with TF2 on two recordings made for it: the same words, colors and places; the seconds follow TF2's source and were not compared. Outside arena a SourceTV demo has no such panel, by TF2's source.
- **"The round begins in five seconds" (B1309).** The announcer counts down to a match, in every kind of demo, and in Mann vs. Machine the music of a wave begins; in a competitive match the doors with both teams close over the screen and the crosshair goes for the last ten seconds. TF2 makes these by itself and leaves nothing of them in a demo, and no version had them. Compared with TF2 on the start of a match from demos.tf: the same five calls at the same moments; the music, the doors and the crosshair follow TF2's source and were not compared.
- **The stopwatch of a payload or attack and defend match (B1309).** Beside the match clock: "Capture time not yet set" in the first half, then the time and the points the other team has to beat, and whose time it is. No version had it. In a SourceTV demo TF2's own black bar at the top hides it, and so does ours; a player's recording has no such bar. Compared with TF2 on `pl_upward_f12`: the same words, times and points in the same place.
- **What a server or a map writes on the screen (B1309).** Lines in color where the server puts them, faded in and out or written out a letter at a time, as community servers use for damage, timers and messages; and the white line in the middle of the screen, such as why you cannot build here. No version had either. Compared with TF2 on a recording made for it.
- **What a player's own weapon shows as he uses it (B1310).** In a demo a player recorded himself, the Loose Cannon's fuse burns while he holds the shot, the Manmelter draws in smoke and sparks and hums while he holds attack2, and the Short Circuit has its beam, its white sparks and the sound of its shot. No version had any of them. Compared with TF2 in first person on a recording made for it: they look alike; the sounds were not compared. TF2 shows them for the player who recorded and for nobody else, and so does the viewer.
- **With the weapon in hand hidden, its effects stay (B1270).** With `r_drawviewmodel 0`, or while a Sniper is zoomed in, the Classic's beam, a flame or a splash was hidden with the weapon. TF2 keeps them, but for muzzle flashes and a minigun's.
- **The recorder's screen starts afresh as he is back (B1309).** TF2 clears it each time he comes back to life; here a server's old words or a running animation could stay. It follows TF2's source and was not compared.
- **Sudden death says so, and a Halloween boss has his health on the screen (B1309).** So have the banner of a server that waits for players and arena's "Team … VS Team …", which only a server with plugins shows. No version had any of them. They follow TF2's source and were not compared.
- **Hints and a plugin's menu (B1309).** A server's hint in its dark box below the middle, a map's keys and what they do at the right, and the numbered list a server's plugin asks a player to choose from. No version had any of them. The hints were compared with TF2 on a recording made for it: the same words, places and colors; the menu follows TF2's source and was not compared.
- **The menus of an Engineer's and a Spy's tools (B1309).** In a demo an Engineer or a Spy recorded, what he can build and what it costs, what he can demolish, and the nine disguises, as he takes the tool out. No version had them. Compared with TF2 on a recording made for it: the same menus in the same places.
- **What a round asks for (B1309).** In a demo a player recorded, the card near the top that says what his team has to do, for the first fifteen seconds of a round, and the word that he was put on the other team. As in TF2, the card is not there for a map you have played more than fifteen times yourself, nor in a competitive match or a SourceTV demo.

## Changes in 0.1.0-beta.78

- **Signs, arrows and stains are back on all walls (B1323).** In beta.77 those on walls facing two of the four directions, and on ceilings, were not drawn: more than a quarter of all of them, on nearly every map. It was our own mistake of the version before. Compared with TF2 on `arena_lumberyard`. The overhead map no longer has the outlines of ceilings in it, which it had in every version.
- **An Engineer's metal, a sticky's charge and a Spy's disguise on the screen (B1309).** In a demo a player recorded: how much metal he has, with each gain and cost beside it; how far his stickybomb or his bow is charged, and how much of a Loose Cannon's fuse is left; as whom he goes, with what weapon and how healthy he looks. No version had them. Compared with TF2 on a recording made for it: the metal, the sticky's charge and the disguise, the same words, numbers and places. The bow, the cannon and the numbers of a gain follow TF2's source and were not compared.
- **A disguised Spy looks as healthy as TF2 shows him (B1322).** Above his head, and to whoever aims at him, he always looked healed past his most. It follows TF2's source and was not compared with TF2 on screen.
- **Arena mode has its own HUD (B1309).** Before a round the classes of the recorder's team; in it how many of each team still live, under the match clock; after a round who won and how, the score, and what the three best of each team did; the notice that you sit out; the siren. No version had it. Compared with TF2 on one recording made for it, with RED: the classes of three players, the count, and the panel in both halves, with the same words and numbers in the same places. TF2 itself loses that panel through a mistake of its own and shows it only after `hud_reloadscheme`; here it is always there. The notices and sounds follow TF2's source and were not compared.
- **What the game tells a player in the middle of the screen (B1309).** "Take the INTELLIGENCE back to YOUR BASE.", "The ENEMY INTELLIGENCE was dropped!", that you cannot teleport with it, or a map's own words, mostly for three seconds. Seen in demos a player recorded. No version had it. Compared with TF2 on `ctf_2fort` for the intelligence taken and dropped; the others follow TF2's source and were not compared.
- **A player who carries the intelligence sees the large briefcase (B1325).** The two small ones stayed at the bottom of the screen in every version. Compared with TF2. The same mistake kept Robot Destruction's panels from hearing what happens in the round; those were not looked at.
- **In a player's own recording the kill feed and the chat know everyone's team (B1321).** A name was white where the recorder had never been near its owner. Compared with TF2 on one round, the kill feed.
- **The chat stays on the screen beside the panel after a round (B1324).** Beta.77 hid it. Compared with TF2.
- **A sentry under a Wrangler has its laser and its shield (B1310).** The beam goes from the gun to what it aims at, and the shield glows round it in his team's color and fades in a second when it goes. No version had any of it. Compared with TF2 on two recordings made for it, both teams and all three levels: the shield has the same color and lets as much through, halfway through its fade too, and stands a moment longer than a sentry that is destroyed. At level 1 the beam runs to the same place; at levels 2 and 3 it could not be judged.
- **A mini-sentry's light turns (B1310).** It flashes in its team's color while the sentry is in use, and is dark while it is sapped, carried or being built. No version had it. It follows TF2's source and was not compared with TF2 on screen.
- **Mann vs. Machine tells of a lost wave and of a mission won (B1235).** "Wave 3 Failed" with the credits found and spent and two tips, and "Mission Complete" with the credits counted up and their rating. No version had them. Compared with TF2 in two recordings made for it: the same words in the same places. The second goes as the next wave begins; in TF2 it stays until the player closes it, which a recording does not say. The loot of a Mann Up match is not there, since it is in no recording.
- **More weapons glow, burn and flash as they do in TF2 (B1310).** A Huntsman's lit arrow burns in the Sniper's hand, the Classic has its beam while it charges, the Cow Mangler glows as a charged shot begins, a Manmelter pulls flames in with a crit, and the Thermal Thruster leaves a trail from its nozzles. The Righteous Bison, the Pomson and the Manmelter have their own muzzle flash in place of a shotgun's, and the Cow Mangler has one at last. Compared with TF2 in the first person of a RED player, on a recording made for it: the arrow, the Classic's beam, the four guns' flashes, the Manmelter's flames, and the Cow Mangler's glow just before its charged shot. The Thruster's trail, which the wearer does not see, and what other players and BLU show follow its source. The shot a Manmelter fires appears at once, where TF2's fades in over its first two frames.
- **A canteen no longer changes what its wearer's weapons do (B1269).** A Power Up Canteen gives its wearer nothing until it is drunk; here it did at all times, so a Manmelter's shot looked like a Scorch Shot's. By TF2's source it reached other weapons too, such as a flare gun or a flamethrower, which were not looked at.
- **A SourceTV demo that lost what some weapons were is mended (B1320).** TF2 quits on such a demo with `GetClassBaseline failed`. The viewer played it but left those weapons out; now it works out what they were from the demo's other weapons, so a Spy has his knife again. File > Save mended copy, or `tf2demosalvage -m`, writes a repaired file. Whether TF2 plays that file is not known: today's TF2 refuses every demo from before July 2023, and the one at hand is older.

## Changes in 0.1.0-beta.77

- **Damage numbers, hit sounds and the marks of who hits you (B1309).** In a demo a player recorded: the damage they do rises over whom they hit, the healing over whom they heal, bonus points beside what earned them. Red marks around the middle of the screen point to whoever hurts them. A Demoman sees how many stickybombs are out, or with a shield how far the charge is. No version had any of it. Your own TF2 settings count: `hud_combattext` and its like for the numbers, `tf_dingalingaling 1` and `tf_dingalingaling_lasthit 1` for the sounds of a hit and of a kill, which are off as TF2 ships. A SourceTV demo has none of these, as in TF2. Compared with TF2 on one hit: the same red -135 over the same player. The healing, the marks, the sticky counter and the sounds follow TF2's source and were not compared with TF2 on screen.
- **The panel after a round (B1309).** Which team won and how, the score, the round's three best players and the longest kill streak; while it is up the control points, the flag's panel, the chat and the names over players make way for it. No version had it. Arena mode and Mann vs. Machine have panels of their own, which are still missing. The players' Steam pictures are not there, since a demo has none. Compared with TF2 at the end of two rounds: the same words and scores. The rows of the best players, stopwatch rounds and tournaments follow TF2's source and were not compared with TF2 on screen.
- **An Engineer's buildings and a Spy's sapper on the screen (B1309).** In a demo an Engineer recorded, his sentry, dispenser and teleporter stand down the left side with their health, ammunition, metal and kills, and an alarm slides out and sounds when one is hurt, runs dry or is sapped. A Spy sees the building his sapper is on and how much of it is left. No version had them. Compared with TF2 on one recording: a sentry at full health, the same sentry hurt with its wrench out, and a teleporter being built. The dispenser, the alarm's flashing and sound and the Spy's panel follow TF2's source and were not compared with TF2 on screen.
- **A player who dies while turning throws his arms (B1227).** Each limb of a dead body now starts with the motion it had, where all of them had the player's own way alone. It follows TF2's source and was not compared with TF2 on screen.
- **In a SourceTV demo every player has his name and health over his head, through walls too (B1228).** So have buildings and the sappers on them, as in TF2; the player you watch has none. In a demo a player recorded, he sees his own team so while he is dead. In free camera the item panel of whom you last watched now stays up, as TF2's does. `tf_spec_xray_disable 1`, TF2's own switch, turns it off, and so does hiding the HUD. Compared with TF2 on a SourceTV demo; the rules for a recorder follow TF2's source and were not compared.
- **Outlines through walls (B1228).** With `replay_rendersetting_renderglow 1` in your config, players, buildings, the payload cart and the flag have TF2's colored outline, seen through walls; and in a demo a player recorded, a weapon on the ground that he could take and sees has TF2's yellow one. TF2 has it off in demos and so has the viewer; mastercomfig's ultra preset turns it on in both. Compared with TF2 for the players of a SourceTV demo and for weapons on the ground: the same outlines in the same colors; buildings, sappers, cart and flag follow its source. In a demo older than TF2's outlines the cart has one too, found in the map as TF2's server finds it (B1292).
- **A dead recorder is told when he will be back (B1234).** "Respawn in: 5 seconds" under the top bar, as in TF2, with TF2's other words for a last second, a won round and sudden death. It was never there. It follows TF2's source and was not compared with TF2 on screen; on one death it said 5 seconds with 6.0 to go, as TF2 rounds down.
- **Watching Mann vs. Machine, the top of the screen shows the players and not the robots (B1234).** It also had a line of raw text and an empty match clock across it. Compared with TF2 in a recording of one wave.
- **Mann vs. Machine's own HUD (B1235).** The wave and the robots it still has, the health of tanks, the recorder's credits and those on the ground, the bomb's compass and how strong its carrier has grown, and "Wave complete!" with what was found and missed. Also the announcer's countdown and warning of spies. No version had any of it. Compared with TF2 in two recordings; spies, the countdown and a won mission follow TF2's source and were not compared. Still missing: the panel after a lost wave and the loot after a won mission.
- **The scoreboard works again, and Mann vs. Machine has its own (B1235).** Hold Tab. It was a small box in the corner of the screen; now it is where TF2 has it, with the recorder's kills, assists, captures and the rest, the server's name, the map's time and who watches. Both teams had "0 players" in every demo. The rest of the HUD hides while it is up, all but the kill feed, the voice icons and a spectator's name tags over players, as in TF2. In Mann vs. Machine it shows the wave, each defender's damage, healing and money, and the credits of the wave and of the game. TF2 itself opens no scoreboard in a demo a player recorded; this one does. The small pictures in the ordinary scoreboard's rows, for class and ping, are still missing.
- **Fire, smoke and blood go through their pictures at TF2's pace (B1240).** Many effects played too slowly or too fast, so an explosion could stay fire where TF2's is smoke long before: a tank's death burned for five seconds. Compared with TF2 on that one: the same colors at the same moments. Some 1,300 of TF2's effects have the setting that was taken wrong, rocket fire, flames and burning players among them; those were not compared one by one.
- **Sunlight and lamps reach players and props where hills stood in the way (B1246).** Map makers mark the hills behind the play area as no obstacle, and the viewer let them block light, bullets and the camera. Nearly half of the maps have such hills, `cp_process` and `cp_snakewater` most of all, so near them a player or a prop could be in shade where TF2 has it in the sun. Terrain of glass or grating, `pl_aquarius` has most of it, lets light and bullets through now as well. The hills were found beside TF2 on `mvm_decoy`; the glass follows TF2's code and was not compared.
- **Marks over players' heads stay over their heads (B1242).** The skull of one marked for death, the nemesis mark and Mannpower's powers left a trail of copies behind a player who walked. Compared with TF2 in a recording of one wave.
- **A tank breaks through the boards of its tunnel (B1243).** They fly apart and lie there, as in TF2; no version drew them. The hatch's falling apart now moves to its end too, and so do birds and other Half-Life 2 models a map may have; those were not looked at.
- **A model that takes its light from inside a wall is no longer black (B1245).** TF2 gives it the light beside the wall.
- **No gray shapes in the sky (B1249).** On some maps, `mvm_decoy` for one, the map's own hills showed as flat gray shapes over the horizon. Compared with TF2 from one spot: the same sky.
- **The free camera names whom it looks at, and `spec_player` works (B1239).** In a SourceTV demo the player in the middle of the view is named with his health, as in TF2. `spec_player` with a part of a name, a Steam ID or `#` and a user ID turns the camera to that player, the free camera to just behind him; bind it to a key to jump to someone. It follows TF2's source and was not compared with TF2 on screen.
- **Watching through a dead player's eyes keeps his HUD (B1236).** Until he is back the crosshair, his item panel and his scope's charge stay as TF2 keeps them. It follows TF2's source and was not compared with TF2 on screen.
- **The hatch and the robots' carrier in Mann vs. Machine are lit where the map says (B272).** The hatch of `mvm_decoy` lay near black in the sun. Compared with TF2 on that map: lit alike.
- **Through a sniper's scope far props and lamps' glows do not fade out (B1244, B1247).** TF2 counts the zoom in how far away they are. It follows TF2's source and was not compared with TF2 on screen.
- **Dirt, stains and painted shadows lie on the hills (B1250).** On uneven ground they lay flat under it or stood out of it, so many were missing or cut to hard edges. Nearly every map has some, `koth_harvest_final` more than two hundred. The painted shadow round the hatch in Mann vs. Machine is soft, not a dark patch (B1290).
- **Roads and wheel tracks run on without a break (B1251).** They are laid in pieces, and each piece had its picture at its own size, so a road jumped at every joint. Nine maps in ten have such marks. Compared with TF2 on `koth_harvest_final` and `cp_dustbowl`: the roads run as there. A few signs and stains TF2 never shows are gone too, such as a "no trespassing" sign in mirror writing on `pd_watergate`.
- **The grates of spawn doors and setup gates are back (B1254).** The doorway stood empty, and so did other things a map hangs from a mover you cannot see: two maps in three have some. Compared with TF2 on `cp_dustbowl` and `pl_badwater`: they stand where TF2 has them.
- **Far fences, grates and stripes look as in TF2 (B1256, B1258).** Seen from afar their wire vanished and black stripes went pale, since the viewer used smaller pictures of them than TF2 ever does. Everything far away is a little sharper by it. Compared with TF2 on `cp_dustbowl`, `pl_upward`, `cp_gullywash_final1` and `cp_process_f12`; in motion they shimmer as much as TF2's.
- **`mat_picmip` works (B1262).** A config that sets it was not heard: textures are now as sharp or as soft as TF2's at the same value, from `-10` to `4`, at once when it changes. With nothing said every texture stays at its full size, sharper than TF2's own default; even TF2's sharpest, `-10`, leaves 67 of its textures at half. Compared with TF2 on `cp_dustbowl` at `-10`, `0` and `4`: the same picture, except that at `4` signs and metal turn white in TF2 and not here (B1264).
- **Marks a map's maker put on its walls are there, and so is the blood from before a recording (B1263).** Patches of paint, stains, posters and petals were missing on thirty maps, `koth_los_muertos` and `ctf_2fort` among them. A demo a player began in the middle of a match also starts with the blood, scorches and bullet holes that were already there. Compared with TF2 on `ctf_2fort`: the same patches in the same places.
- **A map's own explosions are there (B1074).** Some maps set them off themselves, such as the cauldron of `koth_bagel_event` with its fireballs, and the viewer showed and played nothing. Now there is fire, smoke, sparks and chunks, or a column of water where one goes off in water, each with its sound. Compared with TF2 on that cauldron and in the moat of `ctf_2fort`: the same size, colors and pace. The sounds were not compared. Found with it: the glows of suns and lamps were drawn upside down; they stand as TF2's source has them now.
- **Maps have their own colors (B1253).** A map can tint the finished picture, and about every fourth does: `cp_badlands` is lighter and warmer by it, `cp_snakewater_final1` less blue. The viewer left it out. Compared with TF2 at five spots of those two maps: the same colors. It is in pictures and movies too; `mat_colorcorrection 0` or `mat_colcorrection_disableentities 1` in your config turns it off, as in TF2, and configs made for speed may have them.
- **The pieces of a player blown up leave blood where they land (B1230).** Streaks on floors, walls and steps, which no version had. Compared with TF2 on one fight: in the same places, about as many.
- **A dead body falls from where the player was (B1094).** It started where the killer had seen him, which with a killer's high ping was a step or more behind him, so it jumped back as he died. Compared with TF2 on one death in the air: the body flies the same way, and rises as TF2's does. What beta.76's notes said of that body was a fault of the comparison.
- **The eyes of Mann vs. Machine's robots glow (B1102).** Blue, or orange on the hard ones, as in TF2. Compared with TF2 in a recording of one wave.
- **From inside a wall you see what TF2 shows from there (B1210, B1229).** The sky is black and most props are gone while the camera is in the wall. Many maps also have hidden shapes inside their buildings and hills that tell TF2 which props cannot be seen, and the viewer now goes by them as TF2 does; from anywhere else that changes nothing you see. `r_occlusion 0` turns it off. Compared with TF2 on `koth_overcast_final`.
- **A body that flies far is drawn where it lands (B1219).** If the place of the death was out of view, a corpse or a piece of one that flew into view could be missing. It follows TF2's source and was not compared with TF2 on screen.
- **A blue player blown to pieces leaves blue pieces (B1231).** They were always red. It follows TF2's source and was not compared with TF2 on screen.
- **With HDR on, grass is as light as the ground it stands on (B1226).** TF2 brightens and darkens the picture as your eyes would, and the viewer left the grass out of that. How much it shows depends on the place: in 2fort's yard it is little. It follows TF2's source and was not compared with TF2 on screen.
- **The far trees of a map's horizon keep their own color (B1233).** TF2 leaves fog off such pictures of trees, and the viewer laid the map's fog over them, so on `cp_sunshine` the violet woods behind the town were pale gray. Compared with TF2 there: the same color.
- **Grass fades into a map's fog (B1109).** It stayed as clear as near grass. The difference is small, since grass is drawn only near you. It follows TF2's source and was not compared with TF2 on screen.
- **Steam and hot air (B990).** Something steams on seven of TF2's maps, among them `cp_cargo` and `pd_watergate`, and on two more, over the fans of `pd_nutcracker` and in `koth_rotunda`, the air shimmers. Neither was drawn. Set beside TF2 in recordings made for it on `cp_cargo` and `pd_nutcracker` (docs/RISKS.md, B990): the steam is as thick and as bright, and the shimmer smears the same wall.
- **Text that hangs in the world (B1201).** Community maps and server scripts can put lines of text in the air, some of which turn to face you or run through the colors of the rainbow. None was drawn. Compared with TF2 on a recording made for it, in all thirteen fonts: the same letters in the same places. No map of TF2's own shows any.
- **A camera that stays put and turns to the player (B1108).** Bind a key to `spec_mode 3` in your config: in a SourceTV demo the camera stays where it is and follows the player with its eyes, and `spec_next` turns it to the next one. If he dies it waits for him. The viewer ignored that number. TF2's place and angles on a SourceTV demo were compared with where our data puts the players, and agree; pictures were not. After a death `spec_next` now goes to the next player and not to the first.
- **A player who winds up to throw Pass Time's ball lifts it over his head (B1079).** He held it low in front of him until it flew. It follows TF2's source and was not compared with TF2 on screen.
- **The cypresses of the farm maps are green (B1255).** They had orange and violet stripes. Compared with TF2 on `cp_dustbowl`: the same green. `cp_granary`, `ctf_2fort`, `arena_byre` and `tr_dustbowl` have the same tree and were not compared.
- **A damaged demo plays as far as it goes, and says so (B1293).** Its map came up and nothing happened. It ends where the damage is, as in TF2, and the status bar says how long it plays, or that nothing of it does.
- **Demos of 2008 converted to today's TF2 play too (B1297).** Some players rewrote old demos so that today's TF2 opens them, and the viewer refused those copies. The originals played before and still do. A converted demo asks for its own copy of the map, which comes with it.
- **The sign over a capture point shines steadily (B1266).** It went dim and bright, and so did Mannpower's pickups and the markers over fallen teammates in Mann vs. Machine. Compared with TF2 on `koth_bagel_event`; the others follow from the same cause and were not looked at.
- **Mouths move to the lines TF2 has lip movements for (B1267).** Those are about fifty, among them what the Soldier says in his tank taunt and the Scout on his motorcycle, and since beta.72 the mouth stayed shut. Compared with TF2 in a recording made for it, where an Engineer was made to speak one of the tank's lines: the same movements at the same moments. No taunt of a real demo was compared. Signs and screens that scroll or pulse and lamps that flicker now count from TF2's clock; that was not compared on screen.
- **In demos from before July 2010 a sentry is a sentry (B1299).** TF2 numbered buildings otherwise then, so a sentry had no name over it and was listed as a sapper when it was destroyed, and a teleporter's exit as a sentry. Seen on a demo of 2008.
- **In demos from before July 2010 shots and explosions are the right weapon's (B1300).** TF2 numbered its weapons otherwise then, so in a demo of 2008 a sniper's shot sprayed ten pellets, a minigun fired one bullet where it fires four and without their spread, pipes and stickies went off with a rocket's sound, and a rocket that struck a player burst as one on a wall. The old numbers were read in the clients of that time and in 25 demos.
- **In demos from before July 2010 who burns burns (B1301).** TF2 numbered what a player is under otherwise then, so nobody burned, was wet with Jarate or bled, and a player being healed could be taken for one who feigns death. The old numbers were read in the clients of 2007 to 2010 and checked on demos of each time. In a demo from before Pass Time, 2015, a recorder who flies about as a spectator does so again, where the camera hung behind whoever they last watched.
- **Plasma dissolves the dead, and the Phlogistinator leaves ash (B1303).** One killed by a Cow Mangler, a Righteous Bison or a Pomson glows, turns black, floats up in a cloud of sparks and is gone in two seconds; the Cow Mangler's charged shot does the same to the pieces it leaves. One killed by a Phlogistinator is a swirl of ash. In the viewer they lay there like anyone else. Compared with TF2 on a demo made for it; the sounds were not listened to.
- **Bodies float, and what falls into water splashes (B1302, B1074).** A corpse that falls into water goes under, comes up and floats, where it sank like a stone. So does a piece of one or a loose prop, if it is of stuff that floats; one of metal sinks, slower than before. The corpse, and the weapon and ammo box a player drops, throw up foam and drops with a splash you hear, and leave rings; slow ones leave only rings, and `cl_show_splashes 0` works as in TF2. Compared with TF2 on a death over the moat of `ctf_2fort`; slime was not looked at, and the sounds were not listened to.
- **Damaged demos of a LAN are mended and play whole (B1294).** Two servers could record into one file: a few bytes near its start are lost, or one match breaks off in the middle and another goes on. The viewer puts such a file right as it opens it and plays the two one behind the other. File > Save mended copy, or `tf2demosalvage <demo> -m -o mended.dem`, writes it to a new file; the damaged one is not changed. All twelve damaged demos of the i46 LAN of August 2012 play to their end, two of them with ten moments missing between them. In ten of them every player has his name. In the other two, players who were there before the recording began are "Unknown" and a number, unless you put the match's server log beside the demo under its name, `match.log` for `match.dem` (B1298). Where a second match goes on, a class, a weapon or the match clock can be wrong or missing until it changes.
- **Who calls for a medic has the red cross over his head (B1307).** Your own team's calls show in a demo a player recorded, and the lines of the voice menus stand in the chat: "(Voice) name: MEDIC!". Neither was ever there.
- **"CRITICAL HIT!!!" stands over whom the recorder hits (B1308).** So do the words for a mini-crit, a double donk and a stomp, each with its sound, and the green or red plus over one who is healed by a hit. A dispenser has its beams to those it heals and its hum, one who dives into deep water leaves bubbles and drips as he comes up, and a spy who stands about smokes. No version had any of these. The words were compared with TF2 on one hit; the rest follows TF2's source.
- **The announcer says who won, and a round starts with its music (B1314).** "Success!", "You failed!", the music of a round's start and end and the sound of a captured point were missing in every version where the server leaves them to the game to play. In a SourceTV demo you hear those of the team you watch, and in free camera neither's, as in TF2.
- **The chat tells who joins, leaves and changes team (B1313).** So it does who finds an item, who earns an achievement and which server setting changed, each only as `cl_chatfilters` lets it.
- **Dry stems and other plants no longer shine in the shade (B1317).** On `cp_granary` and other maps some were as bright as in full sun.
- **A dispenser's screen shows its metal (B1315).** It was a black hollow; now the gauge is lit and its needle swings to what is in it, as in TF2.
- **A Spy's watch shows his cloak (B1318).** In first person its face was empty; now the bars on it, or the pie of the Dead Ringer and the other pocket watches, tell how much is left. The bars were compared with TF2, the pocket watches follow its source.
- **Fire licks in from the edges of the screen while the recorder burns (B1312).** Compared with TF2 at two moments of one demo: the same fire in the same places.
- **What hangs from a player turns as TF2 turns it (B1265).** The far end of a heal beam and the pluses of an overheal had the axes of his body. It follows TF2's source, was not compared with TF2 on screen, and is hard to see.
- **The scoreboard shows classes, pings, dominations and kill streaks (B1319).** Those cells were blank. As in TF2 an enemy's class is hidden in a demo a player recorded and shown in a SourceTV one, and who dominates the recorder has the nemesis mark. `tf_scoreboard_ping_as_text 1` gives the ping as a number.
- **The scoreboard counts each team's players (B1311).** It said 0 on both sides. The time until a dead player is back was wrong by it too, on servers with long respawns.
- **The dust a taunt's kart throws up stays behind it (B1206).** It lay over the kart's own rim. Compared with TF2's film of the same landing: the rim is clean in both. The cause is general: TF2 draws some hats and weapons with see-through or glowing parts twice over, so they stand cleaner before smoke, and those parts are denser and brighter than they were. None of those was looked at beside TF2. What hangs on an item, such as a festive weapon's lights, is now drawn together with the item, as TF2 does.

## Changes in 0.1.0-beta.76

- **Water reflects (B1221).** The water of `ctf_2fort`, and of any map whose water has a reflection picture, was clear and flat. It has its waves now, with the sky and the banks in them, as in TF2.
- **Materials that a map changed for its reflections move again (B1222).** The waves of such water stood still, and by the code so did any wall that moves or blinks and also reflects.
- **The gun in hand stands where it would had you played there (B1216).** After a jump it was at another point of its swing. A spy's watch now swings on its own, as in TF2.
- **What hangs on a spring is where it belongs after a jump (B1224).** A botkiller's head or a hat's tassel stood elsewhere each time you jumped to the same tick, and on a recorder's own gun it could fill half the view. It lands in the same place now, but for less than a pixel.
- **What is right before the eye is cut away, as in TF2 (B1212).** A rocket fired by the recorder showed its tail as a dark disk over half the picture for a tenth of a second. TF2 draws nothing of the world nearer than 7 units, and now the viewer does not either.
- **The recorder's own shots are there for many more weapons (B947).** In a demo a player recorded, his TF2 makes his gunfire itself, and the viewer did not know how for the Force-A-Nature, the Beggar's Bazooka, the Widowmaker, the Cleaner's Carbine, the Huntsman, the Classic, the Cow Mangler, the Bison, the Pomson and others: no sound, no tracer, no bullet hole. A disguised spy's gun was silent too, and so was any gun while attack2 was held or while a Mad Milk, a Jarate or a ball recharged. They are there now, each as often as the server counted it in two demos made for this, and the Force-A-Nature pushes the scout as in TF2. A minigun's sound was compared with TF2's and is the same to about 1 dB. Demos of a match with these weapons were not looked at.
- **The recorder's view moves as his own did (B1106).** In a demo a player recorded, the picture now kicks up when he fires and rolls when he lands hard, sinks into a crouch instead of jumping to it, glides up and down stairs, and shakes where the map or the game shakes it. The viewer kept it still for all of these. The kick of a shot was compared with TF2 on the same demo, frame by frame; the landing, the crouch, the stairs and the shake follow TF2's published source and were not compared.
- **The shadows baked into a map have soft edges, as in TF2 (B1084).** TF2 turns `r_lightmap_bicubic` on by itself the first time it starts, on any card with DirectX 9.5 or newer. The viewer had it off, so the edge of a shadow on the ground was angular, with corners you could see. It is on now, and a `r_lightmap_bicubic 0` in your `autoexec.cfg` turns it off, as there. `mat_filterlightmaps 0`, TF2's switch for blocky light, works too. The ground beside a shadow is now within a fifth of a brightness step of TF2's in the view it was compared in.
- **An effect far away is left out where TF2 leaves it out (B1209).** Many effects say from how far they are drawn, and the viewer did not ask. On `koth_overcast_final` that made the snow storm nearly twice as thick, with a dense ball of flakes in the distance.
- **A cable far away is a whole line, as in TF2 (B1211).** It broke into short dashes. A rope of a light color is also darker than it was, as TF2's shader has it; a black cable looks the same.
- **A wall has no back (B1208).** From inside a wall, or from outside the map, you look through it into the map, as in TF2. The viewer drew both sides of every wall and floor. TF2 also leaves out the props and the sky while the camera is in a wall, which the viewer does not yet (B1210).
- **Rooms behind a shut door, and what a doorway hides, are no longer worked on (B1214).** In a demo a player recorded, the viewer now asks the map's area portals as TF2 does, from the recorder's own view. The picture is meant to be the same, and it is no faster: this is TF2's way, not a gain. In a SourceTV demo TF2 does not ask them, and neither does the viewer. A free camera still sees every room too, which is the viewer's own rule. `r_portalsopenall 1`, with `sv_cheats 1`, turns it off.
- **The red no-entry sign is on the other team's spawn doors (B1099).** No version of the viewer drew it. It fades in as the player comes within 800 units, and his own team's doors have none, as in TF2.
- **Leaves and branches end where TF2 ends them (B514).** Their shape is cut out of a picture by how solid each point of it is. The viewer kept everything more than half solid, TF2 only what is more than 70 percent, so ours had a thin dark rim around them.
- **Dropped ammo boxes lie the way they fell, and rotating parts of a map turn (B1089).** Demos from 2010 on send the angles of these two in a form the viewer did not read, so every box stood square to the map and what a map spins, like the radar dishes of `cp_steel`, stood still. Both were compared with TF2.
- **A rocket the recorder fires no longer starts with an orange cloud over half the screen (B1080).** An effect was drawn one picture too early, before its first particles had taken their size. TF2 does not draw that picture, and now the viewer does not either, for effects in the world and on the weapon in hand.
- **An arrow or a Dragon's Fury shot that just misses you whooshes past (B1034).** In a demo a player recorded, TF2 plays that sound in their ears for a shot of the other team's; the viewer had neither. An arrow's was compared with TF2's sound in the same demo; the Dragon's Fury's follows TF2's published source and was not.
- **With the weapon in hand hidden, the recorder's healing beam starts where TF2's does (B1083).** With `r_drawviewmodel 0` the beam came from the medigun other players see, too low and too close. The hidden weapon now stays in its place unseen, as in TF2. The recorder's own flamethrower and bullet tracers start at the hidden weapon too; the tracers were not checked beside TF2.
- **Smoke, fire, explosions and splashes fade where they meet the ground, a wall or water (B1081).** They were cut off along a hard line, most plainly a rocket's glow on the floor before you. As in TF2, only what is within about 200 units of your eyes does, and not in a reflection. Compared with TF2 on a flame at a pool of `koth_toxic` and on rockets fired between shrubs.
- **A jump in a paused demo shows the tick you asked for (B954).** Above 60 frames a second it could show the one before: by calculation about one jump in ten at 144 and one in three at 1000. While paused, the weapon in hand also stands as in TF2's paused picture (B951), which was not compared by eye.
- **A solid part of the map that hangs from a moving model stops shots where you see it (B942).** No map has been found yet that has one.
- **A Caber that has gone off is a broken one, and a weapon with a style of its own shows it (B957).** The viewer chose the right model and then drew the item's plain one over it. In the player's own hands it stayed whole too, and so did a broken bottle, a broken sign and a half-eaten Sandvich (B1091). The Caber was compared with TF2 in the same demo, from outside and in the player's eyes; the others were not. As in TF2, a player you watch has a whole one in hand again when he draws a spent Caber a second time. In a taunt picked from the loadout TF2's playback keeps the weapon in the hand, and so does the viewer; a taunt whose prop TF2 does show has not been found in a demo yet.
- **Some hats and sounds that arrive in the middle of a demo have their right names again (B1087).** The viewer read a few names without their beginning, or with another's, so it could not find the file. In 24 demos from 2007 to 2026 that was 31 names of 1,631: 25 weapon sounds in a demo of 2010, and six hats in one of 2011 and a later one. Nobody has looked at or listened to them in the viewer yet. Text made from a demo by an earlier version may have the broken names in it; if so, turning it back into a demo stops with a message, and the text has to be made again.
- **Dead bodies are no longer flung too far (B1093).** A corpse started with the speed the kill had given the player and then got the blow on top, so one hit by a rocket flew down the hall where in TF2 he folds up and drops. It now starts with the player's own movement, as TF2's does. In a death filmed in both he lands in the same place. One corpse of another demo still rises where TF2's does not, and it is not known yet why (B1094).
- **Eyes glow on a kill streak (B1056).** A player whose weapon has a professional kill streak kit has light in his eyes from five kills on, a stronger one from ten, and a flash at each kill, in his kit's color. The viewer showed it only in the HUD's small picture of him. Set beside TF2's film of a recording made for it, the flashes come within a frame of TF2's. Two differences are known: as he cloaks, the light stays in front of him where TF2's goes behind, and just after a jump a glow whose kit has two colors shows one of them.
- **Halloween paint spells show (B1009).** A hat with a spell such as *Die Job* or *Chromatic Corruption* changes color all the time while it is Halloween, on a Halloween map or at a full moon, as in TF2. The HUD's item pictures still show the ordinary paint.
- **An unusual hat's effect is on the hat right after a jump (B1014).** If the hat was out of view, the first two seconds of it stood at the middle of the map instead.
- **The air of a map has its dust and smoke, and its wind blows (B990).** Specks drift in the light of 87 of TF2's maps, torches smoke on three, and thin smoke hangs in 2fort's resupply rooms and Steel's pit. On 25 maps a wind moves the dust and the ropes. Set beside TF2's pictures of the same moments: Cascade's dust and a rope of it in the wind, Lakeside's torches and Steel's smoke look the same, and 2fort's smoke is still almost twice as thick as TF2's. Egypt's and Perks's torches were not looked at. Snow falls on the four maps that have it, Snowfall, Overcast, Chilly and Wutville's event; it falls round a free camera too, and a jump lands in air already full of it.
- **The smoke of a bullet that hits concrete or metal is as thin as its material says (B1105).** It was drawn about four times too thick, or its dust was, depending on what else the demo had loaded. So were a part of the vomit of the Bonzo the All-Gnawing effect and one money taunt's trail. This follows TF2's source and was not compared by eye.
- **The cables and ropes of a map are back (B1104).** Since beta.72 none was drawn, nor the colored lights that hang on them at Smissmas.
- **A burning player glows (B1092).** In TF2 the skin of a player on fire turns to embers, and a corpse that died on fire goes on burning. The viewer drew flames around him and left his body as it was, in every real demo. It now looks as in TF2, compared on one fight; the corpse has its own small flames too. A player in Jarate turns yellow the same way, and one frozen or shocked to death has his cold or his sparks; no demo with those was at hand, so they follow TF2's source and were not compared.
- **A stunned player reels, and a moving taunt looks as in TF2 (B961, B899, B1095).** A player whose controls a stun takes had stood still under his stars; he now staggers, sways and comes to, and keeps the stars to the end. In a taunt you drive or walk in, such as the Victory Lap, the recorder leans into his start and stop, the car is there from the first moment, and when the taunt ends the view turns back to where he looks. Compared with TF2 in a recording made for it.
- **The bumper cars of the Halloween maps are there (B1097).** A player in one sat in the air. The car now has its team's color, trails at its wheels, its shadow and its engine, and it sounds when the recorder jumps or hits a wall. Compared with TF2 in a recording made for it; its brake sparks, its smoke and the cage were not. A parachute over a car is still missing.
- **Many unusual, taunt and teleporter effects glow as in TF2 (B1202).** Their beams and trails were painted over what is behind them; TF2 adds their light to it. Seen beside TF2 on the bumper car's trails, not yet on the others.
- **377 particle effects have their own parts (B1205).** The viewer mixed up one in ten of the pieces TF2's effects are made of: it went by a label in the file that is often left over from another effect. The Cow Mangler exploded like an ordinary rocket, the Gas Passer splashed milk, the rainbow flamethrower burned plain fire, and some 300 unusual effects lacked a piece or had a wrong one. The pieces are now the ones TF2 takes. Seen beside TF2 on one of them, the dust of a taunt's landing kart (B1098).
- **The Rocket Jumper's and Sticky Jumper's blasts are their own small puff, and a blast in water is a water blast (B1207, B1074).** The first had always been drawn as a full explosion, the second as one on dry land. The water blast was compared with TF2's.
- **Two silent sounds play: a player who is stunned, and a Medic who dies with a full charge (B1204).** Their files are packed in a way the viewer could not read. The first was compared with TF2's sound of the same demo.
- **A demo recorded before its player joined a team starts at the map's overview camera, as in TF2 (B1096).** The viewer stood where the player had been put.
- **You hear the recorder jump (B1203).** TF2 plays the step of the ground he leaves, which only his own game knows. Not compared by ear.
- **The lighthouse of `koth_overcast_final` sweeps its beam across the sky (B1213).** So does any other spotlight of a map that turns. None was drawn. Compared with TF2's film of the same demo.
- **Distant lamps, light shafts, ropes and smoke stacks fade into a map's fog (B1109).** They stayed as clear as near ones. The light shaft was compared with TF2, the others follow its source. Grass still takes no fog.
- **The payload cart sounds from its nearest end (B1028).** The viewer had its rolling come from the middle. In a recording made for it, level and side match TF2's within about a decibel as the cart goes by.
- **Pull out your headphones and the sound goes on (B1057).** The viewer fell silent until it was opened again. It now follows Windows' default output within about two seconds. Tested without a real device so far.
- **Small sound faults (B1022, B1058, B783, B795, B798, B799, B802).** `snd_soundmixer` works while a demo plays. A player who is speaking as a movie starts is in time in it. A far bullet, or one that hits a player it leaves no mark on, no longer uses up sounds or bounces where TF2's does not, a sniper's shot without the scope makes no flesh sound on a RED player, as in TF2, and a bullet goes through a grate before it sounds. These follow TF2's source and were not compared by ear.
- **Hats fall off the dead (B1008).** A hat, a mask or a Chargin' Targe that TF2 throws from a dying player was gone the moment he died. It now flies off, falls, lies there for 15 seconds and fades, as in TF2, also from a player who is blown up. Compared with TF2's film of two deaths: it starts in the same place and has the same color, and the one that was filmed to its end went at the same time to about a fifth of a second. A hat only Pyrovision shows falls for everyone here. A player backstabbed into gold no longer plays a death animation first, and one backstabbed into ice always does, as TF2's source has it; neither was compared by eye. Which way it flies TF2 rolls anew each time it plays a demo, so that cannot be the same; in the viewer it is the same each time.
- **`spec_mode` with a number picks a view (B851).** `spec_mode 4` is first person, `spec_mode 5` third person and `spec_mode 7` the free camera, as in TF2, on a key or in a config. TF2's other numbers do nothing here, and the log says so once (see *Known gaps*). The free camera has a key of its own now, `CTRL+g`.
- **A file too large to read no longer closes the viewer (B1046).** A map, an archive or another file in your TF2 folder that is larger than your memory could end it. Past a limit several times what TF2 ships (1 GB for a map, 256 MB for one other file), the viewer goes on without the file, and says so for a map. A large `.vpk` opens, since only its list of files is read. A settings file that cannot be read is no longer replaced by the defaults when you change a setting; the viewer says the change is for this session only.

## Changes in 0.1.0-beta.75

**What was compared with TF2 and what was not.** One spawn room, one shot in a closed room and one fight were set beside TF2's own films of the same demos. Underwater sound, open places and the echoes a map asks for by name were not, and nobody has listened to any of it yet.

- **With HDR off, walls, floors and ground are as bright as TF2's (B514).** Many players have `mat_hdr_level 0` in their config, and the viewer reads it from there. It then drew every surface of the map about a third too dark, and most of all what lies in the shade. TF2 stores a map's light in another way with HDR off, and the viewer now does the same; a map made without HDR light goes this way whatever your setting. Measured beside TF2 in one view outdoors and one indoors on `cp_process_f12` and two on `itemtest`: most of each picture is within a few percent of TF2's light, the middle value within about one. With HDR on nothing changes.
- **Rooms echo as they do in TF2 (B1020).** TF2 measures the room you stand in and sends part of nearly every sound through an echo made for it, so a tunnel, a yard and a closet sound different, and everything is muffled under water. The viewer had none of that, and sounds indoors were louder and drier. It now does the same, in playback and in movies, with the echoes in your own TF2's files. In a spawn room every part of the sound, from the lowest hum to the highest hiss, is within 0.2 dB of TF2's and the echo comes at the same moment; a shot in a closed room echoes at TF2's time in each ear, 0.3 dB quieter than there (B1053); and a fight is within 0.3 dB of TF2's in all but its first two seconds (docs/measurements/2026-12-26-room-echo-beside-tf2.md).
- **TF2's settings for it work.** `dsp_enhance_stereo`, which mastercomfig turns on, `dsp_slow_cpu`, `dsp_volume` and the rest are read from your config; the user guide lists them. A demo a player recorded sets most of them itself, as in TF2, and your own come back when it closes. Such a demo has no underwater effect; that is how TF2's program file reads, and it has not been checked in TF2. The echoes are made from your own TF2's `scripts/dsp_presets.txt`, so without one there are none.
- **The viewer mixes its own sound now, as TF2 does (D304).** It prepares sound about a tenth of a second ahead, on a thread of its own, so a slow picture does not interrupt it. Only the whole program standing still for longer than that would leave a short gap; two minutes of play counted on the author's machine had none, nor did dragging, resizing or a jump (docs/measurements/2026-12-26-room-echo-beside-tf2.md). `snd_mix_async 0` gives TF2's own way, without the thread.
- **The viewer no longer stands still for seconds beside a busy program (B1069).** With every processor in use by something else, picture and sound could stop for up to two seconds: 2.1 measured with beta.74 on four processors kept busy, and 0.06 now, at the same frame rate (docs/measurements/2026-12-26-collector-stops.md). In play on a machine with processors free, a stop was up to a quarter of a second and is now under a tenth.
- **A demo goes on while you drag the window.** Dragging or resizing it, opening the menu of its title bar, or opening a file dialog, used to stop the picture until you let go. Both picture and sound go on now.
- **You can choose the sky (D307).** *View > Sky* lists the skies of your TF2, your own `custom` ones too, and draws the one you pick on every map, at once and in movies as well. *The map's own* goes back to the sky the demo's server used, and is what you get until you choose. A night sky on a day map changes the sky and nothing else: the light, the hills beyond the walls and their fog stay the map's. Water that draws its own reflection mirrors the new sky; other water, shiny metal and glass mirror the old one.
- **The sky is the one the demo's server set (B1066).** Usually that is the map's own, but a server or a map can change it, also in the middle of a match. The viewer only looked at the map. A sky that cannot be found is replaced with TF2's default one, as TF2 does, instead of none.
- **Cheat settings work in a demo whose server allowed them (B1071).** TF2 turns `sv_cheats` on with such a demo, so a key bound to `cl_drawhud 0`, for example, works in it without more. The viewer waited for your own `sv_cheats 1`.
- **The Bison, Pomson, Cow Mangler, Manmelter and Phlogistinator spark in the recorder's hands (B1073).** TF2 gives these to the player's own weapon now and then, and the Manmelter a hum each time it is ready again. When exactly a spark came is not in a demo, so it comes about as often, not at the same moment. Compared with TF2 on the Manmelter, the Phlogistinator and the Cow Mangler.
- **Other players' flamethrowers burn green on Halloween (B1033).** A flamethrower with the Halloween spell looked like any other unless it was the recorder's own. Compared with TF2 in a recording made for it.
- **Water that is a moving part of the map counts as water (B1033).** A flame goes out in it, a bullet splashes, a rocket leaves bubbles and the recorder swims. The viewer knew only the water built into the map. The flame was compared with TF2 at a pool of `koth_toxic`: it ends at the same place, but TF2's fades softly there and ours is cut off. The rest is tested, not seen.
- **A sapped building sparks, and so do the pieces of a broken one (B1026).** Some models list effects of their own, which the viewer never started: a sapper's blue arcs, the sparks of a building's pieces, a sentry rocket's trail, a candle's flame, and the blood a player's pieces trail. Sappers were set beside TF2's own film; candles and sentry rockets were not.
- **A damaged building smokes, sparks and burns (B1043).** It gets worse as the building's health falls, and stops when it is mended.
- **Particle effects are the size TF2 draws them (B1072).** Where an effect's file sets one thing twice, TF2 uses the first and the viewer used the last. 27 of TF2's effects have a value that was wrong for that, and many more have their random numbers dealt in TF2's order now.
- **An explosion's chips fly past players and buildings (B1076).** They stuck where they were made when somebody stood close, as in every rocket jump.
- **Effects with two fades use both (B1040).** 51 of TF2's effects, such as a rocket jump's smoke and a Phlogistinator's stream, were drawn as if one of them were always full.
- **The dust a hit throws up has the ground's color (B1030).** A bullet or a bat on a floor in the shade made a white puff; it is now about as dark as the floor, as in TF2. Checked beside TF2's own film of one hit, where TF2's dust shows even a little less.
- **A recorder's taunt is seen from outside, as in TF2 (B1042).** In a demo a player recorded, the view now slides out behind him while he taunts, is stunned, has lost the round or is under one of the Halloween spells, and shows his body, weapon and hats, where you used to stay inside his head. Compared with TF2's own film of one soldier's taunt on `ctf_2fort`; the stun, the lost round, the high five and the Halloween spells follow TF2's published source and were not seen beside it. `tf_taunt_first_person 1`, TF2's own setting, keeps you in his eyes.
- **Every frame of a movie lasts exactly as long as TF2's (B1042).** A frame could be a hair short, so something timed to the first frame of an animation, such as a taunt hiding the weapon, came one picture late. This holds for `host_framerate` too.
- **Behind a player you hear from where the camera is (B1042).** In third person the sounds were placed as if you stood where the free camera had last been.
- **Highlights have their material's color again where TF2 gives them that (B1054).** The ball in 2fort's spawn room was nearly white and is green and orange, and so are the highlights of about 370 hats and clothes, which were white too. A few materials lose a highlight or a bright edge that TF2 never gave them, three of the Spy's coats among them, and 28 have a softer, wider edge.
- **The bottles, cans and cones a map leaves lying about are there (B1037).** TF2 gives these to each player's own game, so no demo holds them and the viewer showed none. They now stand and lie where the map puts them, fall over and clatter when shot, hit or fallen on by a body, and are in the same place after a jump as after playing. A cone was compared with TF2's own film and matches; nobody has listened to the clatter yet.
- **Dead bodies fall the same after a jump as after playing, everywhere (B1037, B1044).** They are part of what the viewer saves as it plays, so a jump no longer has to work them out again. What it saves takes far less memory than before (B1064), so on a long match it can save more often and a jump has less to catch up on. A body no longer lies on a brush that TF2's own game lets it fall through.
- **Shots, flames and the taunt camera stop at a map's other solid pieces too (B1068).** Only doors stopped them. The payload cart's own pieces, gates, and walls a map switches on and off do now, and a bullet hole on one that turns turns with it. In a demo a player recorded, their own steps meet these pieces too.
- **Shots push the dead (B1061).** A bullet that crosses a body, one of its pieces or a loose bottle on its way to a wall or a player pushes it, and marks the wall without throwing up dust, as in TF2. The bottle or the piece gets its own mark and sound. A melee swing or a syringe does it too when it marks something behind. Nobody has compared it with TF2 on screen yet.
- **The viewer no longer closes by itself after its window was resized (B1060).** If the picture had changed size while a demo was open, the first voice heard after that could end the viewer without a word. Every version since beta.66 could do it. After a change of size the HUD's icons and cut-off texts are also measured again for the new size, as TF2 does, and the "You were killed by" panel no longer appears by itself.
- **A HUD picked from the *Hud* menu is drawn at once (B1062).** It used to wait until the window changed size, and then came mixed with the old HUD's icons and fonts. The picture stands still for a moment while it changes, as after a jump, and the latest chat and kill feed lines stay on screen.
- **The window is dark (D302).** The menus, buttons and the list of demos are dark now. *View > Dark window* changes that to light and back, from the next start.
- **The list of demos can be made wider (B1048).** Drag its left edge; the viewer remembers the width, and a demo's name uses the room.
- **The tick counter shows the demo's length again (B1047).** On a long demo it was cut off at the window's edge until you resized the window. Its digits are all as wide as each other now, so it stands still while a demo plays.
- **An old demo's hats are drawn where TF2 has moved their files (B1041).** Valve has moved and renamed many hats since 2013, and a demo from before that drew the red ERROR sign in their place, on a player and on his corpse. The viewer now asks TF2's own item list what the item's file is called today. A few smaller parts that TF2 no longer has are still being looked at.
- **The flamethrower, the sniper's machete and the broken bottle are back in demos from 2007 to 2010 (B1041).** TF2 later remade these three and took the old models out, so an old demo drew the red ERROR sign, across half the screen in a pyro's own view. The viewer now draws today's model of the same weapon, moving as the demo says. Side by side with the original in one 2009 demo, the flamethrower sits in the same place in the hands. The machete and the bottle are done the same way.
- **A weapon taken out in first person no longer skips its draw (B1070).** When a new weapon's first animation had the same number as the last weapon's, the viewer showed the new weapon in a stiff pose until its next animation. An old demo's machete covered most of the screen that way.
- **If you have an old TF2 of your own, old demos can use its models (B1041, D303).** *File > Old TF2 folder for old demos* takes the `tf` folder of an old copy, and a model a demo names that today's TF2 has dropped is read from it instead of drawn as the red ERROR sign. It is off unless you pick a folder, and picking the menu item again turns it off; once a demo has been opened, both wait for the next start. The viewer does not come with such a copy or download one. A copy from the years its files were in `.gcf` archives has to be unpacked first.
- **The first-person hands play the animation the demo asks for in demos from June 2011 to October 2013 (B380).** TF2 has reordered the animations of the hands since, so an old demo's pistol was taken out with the swing of a bat. The viewer now reads each model in the order of the demo's own time. In demos of 2009 and 2010 the scattergun, the sticky launcher, the knife and the medic's hands are right; the other classes' unlockable weapons are still wrong there, because we have no TF2 from then to read the order from.
- **A map's small packed file can no longer fill the memory (B1045).** A file packed in a map that unpacked to more than it said, or an effects file that claimed millions of parts, could end the viewer. Both are refused now. Every version so far had this. A map file that is itself larger than your memory still could (B1046, fixed in beta.76).

## Changes in 0.1.0-beta.74

**What was compared with TF2 and what was not.** The loudness of a gunshot by distance and through a wall, the recorder's own shots, a pyro's own flame and airblast, a minigun, a flame and an airblast heard from across a room, a pipe's and a crit sticky's trail, and syringes and the fireball were set beside films TF2 made of the same demos. TF2's room echo is still missing, so a room sounds different here (B1020). The sound of twelve seconds of a match's opening fight, through one player's eyes, was within 1 dB of TF2's own film of it in every second but the first (`docs/measurements/2026-12-26-a-whole-fight.md`). Nobody has opened the new movie file in a video editor.

- **Sounds carry as far as they do in TF2 (B1038).** Everything more than a few steps away was much too quiet, in every version so far. A fight across the map, a rocket hitting the next room and a teammate's voice are now as loud as TF2's own formula makes them, read from its program file. Sounds close to you barely change.
- **A wall turns down what is behind it (B1039).** TF2 checks the way from your ears to each sound, and to its edges when the straight way is blocked, and plays it up to 8 dB quieter the more of it is hidden. The viewer now does the same, by the rules in TF2's own program file, for a demo's sounds, a nearby player's voice and the map's own ambience. A sound that goes on, such as a hum, gets quieter and louder as you walk around a corner, over about a quarter of a second. Compared with TF2 from inside a closed room, a gunshot outside it plays as loud here as there, in each ear, once TF2's room echo is turned off. With the echo on, TF2's shot is quieter and followed by echoes, which the viewer does not have yet (B1020). No earlier version had this.
- **A point-of-view demo now has the recorder's own shots (B945).** TF2's server never sends a player his own gunfire, so no demo holds it; the player's TF2 makes it from his commands. The viewer now does the same: his gun's sound, his tracers, the holes and puffs where his bullets land, the sound of his melee swings and of what they hit, his sticky detonations, the sticky launcher's and Loose Cannon's charge, and Mann vs. Machine's upgraded shots. Counted on nine demos beside the server's own count of his shots, and compared with TF2's own recording of one short demo: every rocket sounds at 30 and at 66 frames a second, and the Original reloads with its own sound, where the viewer used to play the stock launcher's. In six of TF2's own films his reloads, detonations, refusals and swings sound as often as here, and within a picture or two of the same moment; one refusal came later in one of the films. His gun is about 3.5 dB louder than TF2's, which sends part of it through the room's reverb (B1020). No recording at hand holds the Machina's beam, the submachine gun, the upgraded shots, a jar throw or a charge held long enough to hear, to compare. The dust a hit throws up is too bright, as it was before (B1030). Still missing: the weapons the viewer does not predict yet, such as the Force-A-Nature (B947).
- **A movie is now one file (D300).** *View > Start or stop recording a movie* and `--movie` write a single AVI with the pictures and the sound, uncompressed, where you used to get a folder of pictures and a WAV to put together. It can be longer than 4 GB, up to about 2.3 hours of 1080p at 60 frames a second, and if the recording is cut off the file should still open, short of its last second. At 59.94, 29.97 or 23.976 frames a second it carries the exact broadcast rate. It is as big as the pictures were: about 22 GB a minute for 1080p at 60 frames a second. The viewer now says how much a movie will take and how much is free, and ends it cleanly before the disk is full. The pictures and WAV are still there: add `raw` after `--movie`'s last tick, or use `startmovie clip` as in TF2; `startmovie clip avi` writes the new file. It was opened with `ffmpeg` and Windows' own readers. No video editor has been tried yet.
- **The recorder's hard landings are heard (B945).** The sound TF2's client makes when the recorder lands hard was lost on every frame that read a packet and ran the landing before it. Slamming into a wall now sounds too.
- **Sounds move with what makes them again.** Since the viewer began playing demos the way TF2 does (beta.72), every sound stayed where it started, and the sounds of the player you watch were about 5 dB too quiet. Both are fixed.
- **A pyro's demo no longer stops at the first airblast.** A point-of-view demo whose recorder used the flamethrower's airblast failed with an error (`tf_flamethrower_burstammo`). A medic recorder's Vaccinator shield would have done the same. The bumper car's boost meter now fills in TF2's five seconds.
- **`--movie` no longer crashes after writing its clip (B1027).** The viewer closed its window in the middle of drawing a frame, and sometimes crashed on the way out. The clip was complete, but a script saw a failed run.
- **Every projectile leaves its trail (B1025).** Only a plain rocket had one. Pipes, stickies, flares, arrows, crossbow bolts, the Cow Mangler, the Bison and Pomson, the Short Circuit, jars, cleavers, the Sandman's ball and the Halloween spells now have theirs, with their crit glow, a sticky's pulse as it arms, and the Air Strike's and Rocket Jumper's own smoke. One sent back by an airblast starts again as it does in TF2. A pipe and a crit sticky were compared with TF2's own recording and match; the others were read from the source, and nobody has compared them yet.
- **Syringes and the Dragon's Fury's fireball are drawn (B1032).** TF2's server hides these shots and each player's own TF2 draws them, so the viewer showed a medic or a Dragon's Fury pyro firing nothing. A syringe now flies from the gun with its team's trail, or its crit's, sticks in the wall and marks what it hits, and a recorder who plays medic sees his own. The fireball flies as its shooter saw it. In demos from before the Bison's and Pomson's shots were sent, those are drawn too, but no demo at hand has one to check. Beside films of TF2 a recorder's own syringes, another medic's and the fireball all match by eye. No earlier version drew them.
- **Old versions of `cp_snakewater_final1` are found by themselves (B1018).** At least eight versions of the map have been in use under one name. Six more of them are now kept on `archive.org` and `github.com`, from an archive a tester passed on, so the viewer finds the one your demo was recorded on. One from 2016 is still missing. Old versions of other maps, `cp_badlands` and `cp_granary` among them, are still being looked for.
- **Miniguns and flamethrowers are heard, and flames are seen (B1023).** No earlier version played or drew either, for any player: a demo does not hold them, because each player's TF2 makes them from the weapon's state. A minigun now winds up, spins, fires, crits and winds down with its own sounds, flashes at the muzzle and throws brass. A flamethrower has its pilot light, its flame's sounds, its airblast and its flame, which bends as the pyro turns and slides along walls. Jumping to a moment shows the same flame as playing to it. A pyro's own view was compared with a film from TF2: the flame's color and brightness, its sound as it settles into its loop, and the airblast's rings match; the flame sits very slightly lower. From across a room a minigun, a flame and an airblast are as loud as in TF2's film to within a few percent. The minigun's muzzle flash and brass have not been compared, and nobody has listened to any of it. Still missing: a Phlogistinator's sparks in the recorder's own hands, and the green Halloween flame of other players (B1033).
- **Smoke, fire and other effects are layered as in TF2 (B1023).** The nearer puffs of an effect are now drawn over the farther ones; until now they were drawn in the order they were made. Effects whose material adds to its own light, 41 of them, were too bright, and effects that bend the picture behind them, such as an airblast's rings, were not drawn at all. Expect fires and explosions to look somewhat different.
- **A sound out of earshot behaves as in TF2 (B1023).** A looping sound you cannot hear waits where it is until you can, and a single sound that starts out of earshot is not heard by moving closer afterward. A single sound that fades to nothing while it plays is cut there, and does not come back if you return, except a voice line that moves a face, which talks on unheard. A sound that starts during a freeze cam, too quiet to hear, no longer appears when the freeze cam ends (B1021).
- **A rocket's trail starts at the gun (B1024).** A rocket used to appear about a quarter of a second after the shot, already in flight. Its fire and smoke now start with the shot, as in TF2, and the smoke spreads around the rocket instead of sinking.

## Changes in 0.1.0-beta.73

**What was compared with TF2 and what was not.** The same 17 seconds of one point-of-view demo were recorded with TF2's `startmovie` and with the viewer's, and set side by side: the same number of pictures, and the sound of a quiet spawn room, 4.3 dB too loud before this release and 1.3 dB now. No fight was compared, nobody has listened to it yet, and nobody has opened the files in a video editor.

- **A clip can be exported for a video editor (D300).** `tf2demoview <demo> --movie clip 61000 61600 +host_framerate 60` writes every frame between two ticks as an uncompressed picture, and the sound beside them, then exits. While you watch, *View > Start or stop recording a movie* does the same, and so do TF2's own `startmovie` and `endmovie` from a bound key. The files are the ones TF2 writes, numbered TGA pictures and one WAV, so an editor opens them the same way. Every frame is drawn however long it takes, so a slow computer makes a smooth clip too. `host_framerate` now also works while you only watch, as in TF2. See *Export a clip for a video editor* in the user guide.
- **An old demo is drawn on the version of the map it was recorded on (B894).** Valve's maps keep their name when they change, so an old demo used to be drawn on today's map, with walls and doors that did not match the players. The viewer now reads which version the demo recorded, uses that copy if you have it, and otherwise looks for it: on the download server the demo names, then `fastdl.serveme.tf`, then, for the versions this project keeps, `archive.org` and `github.com`. Those servers see your IP address (see the user guide). When the version cannot be found, the map you have is drawn and the status bar says so; TF2 itself plays such a demo without a word. Looked at on one demo, `corsa_snakewater_11500.dem`, drawn on `cp_snakewater_final1` as it was in 2017. Most old versions are not available yet.
- **Sounds play at TF2's own mix (B1019).** TF2 turns every sound down by its kind before you hear it: nearly everything to 72%, loud explosions to 90%, and almost all of it to 1% while the freeze cam shows you who killed you. The viewer played all of it at full. It now reads TF2's mix (`scripts/soundmixers.txt`) and follows it, so everything is a little quieter than before, a freeze cam goes quiet, and a voice line turns some of the map's ambience down. One background loop also played on for good after you left the area it belongs to: birds from outside went on in a spawn room. It stops now. TF2 also adds the echo of the room you are in, and the viewer does not yet (B1020), so indoors it is still a little louder and drier than TF2.

## Changes in 0.1.0-beta.72

beta.72 changes how the viewer plays a demo. Instead of building a timeline of the whole demo when it loads, the viewer now reads the demo from the front, packet by packet, as TF2's own demo player does, and draws everything from that one player. Most of the rest of this release is what that let the viewer do (effects, decals, corpses, the sniper scope) and how your config and the command line are read.

**What was compared with TF2 and what was not.** These were compared with TF2 at the same demo, tick and camera: the crit glow and its sound loop (B903), a sniper's scope and dot (B998, B989), one lamp and one sun (B988, B995), a resisted player's bubble and icon (B987), the cart's explosion on `pl_upward` and a splash and sky smoke on `cp_gullywash_final1` (B986), an Australium rifle in a watched player's hands (B1002), and each joint of seven classes' ragdolls against TF2's own `vphysics.dll` (B981). Everything else follows TF2's published source or its program files, read by disassembly, and is held by tests; where a bullet says "looked at", a picture of it was seen. No whole demo was watched against TF2 side by side, and no sound was listened to. A number below names the file in `docs/measurements/` or the `docs/RISKS.md` entry that holds it.

**Opening and seeking**

- **Playback is TF2's demo player (D283, B931, B937).** The viewer reads the demo from the front and steps what it shows one frame at a time, as TF2 does. Everything drawn, heard and shown on the HUD comes from that one player, so there is no whole-demo timeline to build at load and none to hold in memory. A played frame that runs long is still one frame, as TF2's frame filter makes it (B931), and playback runs to the demo's own end marker, not to the header's tick count (B937).

- **A seek, a scrub, a rewind and a skip draw what playing to that tick draws (D270, D275, D296).** It is like scrubbing a video file: the same tick gives the same picture whichever way you reached it. TF2's own seek can land a few ticks off its playback, and the viewer's does not (above Valve, listed in `docs/ABOVE-VALVE.md` with its tests). While you play, the viewer keeps small snapshots of the player; a seek resumes from the nearest one behind the target and plays forward a tick at a time, and the HUD hears everything in its reach before the target. While you play backwards the HUD is approximate and becomes exact on the first frame after reverse play stops; `demo_reverse_hud_exact 1` keeps it exact on every frame (D276).

- **A jump to a part the viewer has not read yet keeps the last frame on screen until it has (D284, D292).** A background walk reads the demo ahead of playback and takes the snapshots a seek resumes from. A jump forward past what the walk has reached freezes the last frame until the walk gets there, as TF2 does while it skips (the owner's pick, D292), and then lands. On `z1800` (57,551 ticks) a full walk took 30 to 34 seconds on the author's machine, down from 47 to 54 seconds; a jump to the end the moment the demo opens waits that long. TF2's own skip is faster: about 7 seconds to tick 50,000 of a different demo, `f12` (docs/measurements/2026-12-22-d292-jump-ahead.md; one TF2 run, read from time stamps good to about a second). Another match can take longer: on a full `f12` match, opened and playing, the walk was done about two and a half minutes after the viewer started, and with its snapshots kept the viewer held 4.4 GB of working set (docs/measurements/2026-12-24-full-match-memory.md, one run).

- **Opening a demo loads everything TF2 precaches for it, and peaks at beta.71's memory (B968).** The viewer now offers TF2's whole precache list: 1,151 models on one specimen where beta.71 offered 206 (the difference is taken to be what beta.71 did not load; no build with beta.71's list was measured). On one capture of a 1.4 MB point-of-view demo, `hudref-cp_process_f12-2026-10-17-pov.dem`, the peak working set was 2.4 GB for this build and for beta.71, peak private bytes 4.4 to 4.8 GB against 3.4 GB, and process start to exit 23 to 24 seconds against 20 to 23, with the picture byte-identical to before the memory work.

- **A full match opens in about half the time and in less memory.** On two full SourceTV matches, a whole run (open, go to the middle, play 25 seconds) took 103 to 138 seconds against beta.71's 202 to 214, and peaked in those two minutes at 4.0 to 4.2 GB of working set against 6.0 to 7.1. One of them went on to settle at 4.4 GB (docs/measurements/2026-12-24-full-match-memory.md); beta.71 was not run that long. The viewer also collects its garbage in fewer, larger steps, which ended the short pauses, about 20 a second, while it reads ahead. A single frame still costs more than in beta.71 (see *Known gaps*). One machine, two demos (docs/measurements/2026-12-24-collector-budget.md).

- **A paused frame is frozen (D279, B912 to B917).** While you pause, nothing drawn moves: jiggle bones, the HUD's clock, the bloom amount, a HUD model panel's jiggle bones and the water's scrolling all hold, so two captures seconds apart are the same picture. This is above Valve, which keeps some of these running through a demo pause; playback itself is unchanged. A related fault was fixed with it: the material proxies' clock was never set, so every `Sine`, `TextureScroll` and `AnimatedTexture` material, water's bump scroll included, stood still while a demo played. They now read the client's clock, and water's wall-clock scroll runs on the wall clock as TF2's does (B914, B916).

**Players and weapons**

- **A crit-boosted player's weapon glows, tints and hums (B902, B903, B906, B909).** TF2 draws branching lightning round a crit-boosted player's weapon, tints the model in the team's color and loops `Weapon_General.CritPower`. The viewer never saw the condition (the condition list's word was unread), so it drew none of it. It now draws the glow on every player's weapon and on the local player's view model, follows TF2's rules for when it restarts, fades or ends, and loops the sound. A demoman's shield charge plays TF2's charge-crit sound on the edge when it reaches its crit. This is the one change compared with TF2 on specimens recorded for it: the glow's cool-down redness at ticks 132, 133 and 134 matched TF2's to 0.1 on a red-minus-green score, and the loop's two starts fell the same 652 ticks apart. Of six runs that reached the crit start on one specimen, four started the loop on its tick and two late, for a cause not separated. TF2's loop stop at tick 885 is inferred from the charge-off sound, not read. Nobody has listened to the loop or the charge sound.

- **What a condition puts on a player is drawn (B987, B991 to B994).** A burning player's flames, a resisted player's bubble and icon over the head, the Amputator's taunt ring, and the look of an übercharged player, whose skin, weapon and worn items now take the glow that depends on the angle you see them from. A model that turns in its animation, such as the resist bubble, is lit from the right side (B992). The bubble and icon were compared with TF2 from one recording and one camera; the flames were looked at, not compared. Not built: a taunt's own item effect, Mann vs. Machine robots' radio waves, karts' models and particles, the bomb head, the Supernova's ready effect and the respawn eye's end.

- **A watched player's item shows its own skin (B1002).** TF2 asks the item for its skin, so an Australium weapon is gold and a Botkiller's is its own skin in the hands, in the view model and on the worn model. Compared on `demostf-cp_process_f12-2026-08-08-2207.dem` at tick 69650 through one player's eyes: TF2 draws the rifle's barrel, mounts and bolt in gold, and so does the viewer now.

- **A model's own color, fade and size are drawn (B972 to B974, B976).** An entity's own red, green and blue tint its model, view models included, where before only sprites and beams took them. An entity that fades, such as gibs, shells, props past their fade distance and a corpse, now fades instead of popping out. A player of another size is drawn and struck at his model scale (no demo here holds a giant). An additive material over a translucent texture blends as TF2's does.

- **Animation events act (B963, B965).** TF2 fires events from a model's animation that the viewer used to ignore. A taunt hides and shows the weapon, a reload puts a rocket in a soldier's hand and takes it away, a scout's double jump makes its puff, a first-person gun throws its shell casing, and taunt movement follows. In first person a minigun's barrel and a grenade launcher's chamber now turn (B965; for `c_` models). Not looked at: taunts' own particles, taunt throws, guitar pieces, robot panels and Halloween footprints.

- **Vision flags are applied on the playback side, so Pyrovision, Halloween and Romevision swap models as TF2 does (B873).** The local player's vision flags are computed once per render from inputs the build records for each command, as TF2 does. A pickup, ammo pack or wearable the server gave a Pyro, Halloween or Rome model draws it from the first frame its flag is on. A model a map packs in its own pakfile, and an item's model the wire does not name, now reach the build with their facts. Nothing here was looked at on a screen.

- **Animation and interpolation follow TF2's per-frame state more closely (B860, B870, B871, B878, B880).** Each is a small difference after a rise in the interpolation delay, a new entity, a model change or a sequence change, and none was compared with a TF2 frame. The two clocks TF2 keeps, the run clock and `curtime`, are kept as it keeps them, so a pause takes entities and view models off the interpolation list until their next update, and particles sleep on `curtime`.

**Effects, decals and lighting**

- **Every particle system the demo's server precached now draws, and the ones that did nothing now work (B905, B970, B971, B984, B985).** A map load used to upload textures only for the systems a message named, so an effect the client makes on its own drew nothing; the viewer now loads every name in the demo's `ParticleEffectNames` table, as TF2 precaches each entry as it arrives (on one specimen 12 systems became 6,054; docs/measurements/2026-12-05-b905-precache-every-particle-name.md). Thirty-odd particle functions that TF2's systems name, including the three forces and the velocity, rotation and position functions, are built (B984). A burst that states no per-frame cap now emits, which 1,323 of TF2's 9,743 shipped systems depend on (B970). The two commonest fades, which read names no file states and so ran from full strength over a particle's whole life, now follow the files (B971). An unset control point faces +Y as TF2's constructor makes it (B985).

- **Effects a map places itself are drawn (B986).** Explosions, waterfalls, smoke and drips placed by `info_particle_system` were never drawn. The cart's explosion at the end of `pl_upward` and the splash and sky smoke on `cp_gullywash_final1` were compared with TF2 from the same cameras. Still not drawn: see B990 in *Known gaps*.

- **Bullets and sprays mark more of the world (B964, B969, B1007).** A bullet now stops on the solid entities TF2's does, such as a sentry, and marks them; decal events reach entities and static props; a spray shows where this machine has the picture; an invulnerable player's übercharge ricochets bullets; a building drops its decals when healed to full. A bullet hole or scorch on terrain, which was wound the wrong way and never drawn, now draws (looked at on `tf2-2011-build4604-stv-koth_viaduct` at tick 13884). A hole on a door is drawn by the world's shaders, not the sprites' (B1007; beta.71 had this fault; not looked at).

- **Light glows, suns and the 2D sky (B988, B995, B996).** A map's light glows (160 of the 245 maps TF2 ships place them) are drawn; one lamp on `koth_product_final` added 30.5 to the picture against TF2's 30.6 at the same view. A sun or a trail sprite of the UnlitGeneric shader was too bright whenever its color was below full: lakeside's sun is now within 4 of 255 of TF2's at 14 points, where it was up to 26 over. The 2D sky's corners no longer leave a hole where a map's fog cuts the view short (a gray triangle beside the sun on `koth_lakeside`).

- **Textures and reflections (B977, B993, B1003).** Five texture formats TF2 reads and the viewer refused (ABGR8888 on 78 textures, I8 on 16, BGRX8888 on 10, A8 and BGR565 on one each, measured over the game's and its maps' files) are read instead of drawn as the error texture. Every world texture used to repeat whatever its file said; each now clamps or repeats as its own flags say (seen on the HUD's lock images and on `cp_process_f12`'s sky). With HDR off every reflection was too bright, because a cube map was read without its sRGB curve and scale (B993).

- **A deleted entity is deleted (B997).** After its entities a delta packet lists the slots the server freed, and the viewer read the list and never applied it. A freed entity whose slot was not sent again stayed, dormant, which showed as a lamp lit twice on `demostf-koth_product_final-2026-08-07.dem` (3,948 deletions in that demo). It matches TF2's own entity list after the round restart.

- **A sniper's dot is drawn (B989).** A bot's dot on a wall of `koth_product_final` and the recorder's own through their scope were each compared with TF2: the same place and size, the bot's within 3 of 255 at its middle. Not built: the taunt camera in the recorder's own demo and the Mann vs. Machine laser. Not looked at: blue's dot, a dot on a player, one in water or on a monitor.

**HUD**

- **A zoomed sniper looks through the scope (B998).** The scope, its refraction and hairlines, and the charge meter are drawn as TF2's `CHudScope` and `CHudScopeCharge` do, and the view model is hidden while zoomed. A local sniper and a watched one were compared with TF2 at the same view and tick: the warp, fringes, hairlines and charge strip stand where TF2's do.

**Corpses**

- **A corpse moves as TF2's physics moves it (B978 to B981, B911).** A death animation now plays through and the body goes limp from its last frame (about 1 corpse in 100 plays one); two bodies that start inside each other are pushed apart; the killing blow spins the body about the right axis; and a ragdoll's joints bend the right way, its knees and elbows hinge. Every joint of seven classes was run in TF2's own `vphysics.dll` beside this one and agrees within 0.001 radians a second, with 100-degree turns left out (finding 51). On `z1800` a corpse's physics runs to tick 54,305 (2,205 bodies, read from the viewer's log) instead of ending at tick 21,102, so a death camera after that tick finds a corpse. Open parts are in *Known gaps*.

- **A corpse's gear, fade and time (B975, B1004, B1005).** A corpse's hats keep their paint and class shape. A feigned corpse shows its disguise's gear to the enemy only, as TF2 does. `cl_ragdoll_forcefade` fades a corpse, and `cl_ragdoll_fade_time` follows the watcher's setting (default 15). Not looked at in a picture.

**Config and console**

- **The server's settings take effect at the moment they were set (B839, B843, B848, B849).** A demo's server can change replicated settings in the middle of a recording. The HUD, the game's events, the free camera, the Halloween and Christmas checks, each shot's fixed spread and the interpolation delay now read them as of their own tick, as TF2 does as each packet arrives, where they used to read the values at the end of the recording.

- **A spectator camera key is a key bound exactly to `+attack`, `+attack2` or `+jump` (B844).** In TF2 a key whose whole binding is exactly one of those (case-sensitive) runs `spec_next`, `spec_prev` or `spec_mode` on the press and does nothing else; an exact `+strafe` turns the auto-director on. The viewer does the same, and every other route to those buttons only sets the button (D266, the owner's decision). `spec_mode` with one argument does nothing here (B851).

- **The console is TF2's command buffer (B832, B834, B835, B840, B841).** A command that `wait` put off runs at its tick, `wait 3` waits three console runs, and a config's `wait; screenshot` or `wait; demo_togglepause` acts at its tick. The buffer holds 8192 bytes: a line or alias that does not fit is refused with every command after it and prints `Cbuf_AddText: buffer overflow`. A demo whose server set `sv_allow_wait_command 0` turns `wait` off while it plays. A screenshot during playback needs `cl_playback_screenshots`; `firstperson` and `thirdperson` do nothing on a SourceTV recording and `thirdperson` needs cheats; a buffered `+attack` or `+jump` only sets the button, all as in TF2.

- **`bind` and `unbind` know TF2's key names (B826, B827).** A name TF2 does not know, such as `ESC` (TF2's is `ESCAPE`) or `NUMPAD3` (`KP_PGDN`), prints `"<name>" isn't a valid key` and binds nothing; names match ignoring case, and the keypad, punctuation keys, Scroll Lock and the Application key answer to TF2's names, so a config written in the viewer's old Windows spelling (`NumPad3`, `Oemcomma`) needs TF2's names. The viewer's own chords such as `CTRL+e` can still be bound from a config, which is above Valve. A held menu shortcut such as `CTRL+w` now fires once, not at the keyboard's repeat rate.

- **The launch line is read as TF2 reads it (B828, B829, B830, B836).** All `+command`s are added in one go, and a command of 511 bytes or more is refused with every `+command` after it, the viewer's own folder settings included. One-shots such as `+screenshot`, `+togglefullscreen` and `+resetcamera` run once the window is up and before the named demo opens (above Valve for the viewer's own names; `+opendemo` is skipped on a `--shot` or `--measure` run). An unknown `-flag` takes its value with it (`-threads 4 a.dem` opens `a.dem`), but a `.dem` or an existing folder is never taken as a value, so `-novid a.dem` still opens `a.dem` (above Valve); the viewer's own switches that take no value (`--autoplay`, `--colours`, `--windows`, `--first-person`, `--third-person`) keep the word after them. `-h` is TF2's window height, not help; `--help`, `-?` and `/?` still show the help.

## Changes in 0.1.0-beta.71

None of these changes was verified by looking against a TF2 frame. Each follows TF2's published source or its binaries, read by disassembly, and is held by tests. Each merge in this release passed the merge gate: all twelve test assemblies at or above their floors with no failures, then the UI suite with none failed on its final run (see *What has been verified*). Most of this release is how your config and the command line are read, which now follows TF2's own code.

- **Config text is read the way TF2 reads it (B820, B823).** A config line, a key's bind and an alias body now run through one dispatcher, in TF2's order. `exec` works from a config and reads `cfg/<name>` from the same places your configs come from, with TF2's refusals. A file's lines end at a control byte and are capped at 1023 bytes, and a NUL ends the file. One command's work is bounded (nesting depth, 256 execs, 4096 alias runs a line; none of these bounds is read from TF2). Config text is split into words by bytes, as TF2 does, so a word ends at any byte of 0x80 or more: `bind k café` is five words in TF2, and now here. A cvar set takes the rest of its line, trimmed as TF2 trims it, and a UTF-16 `settings.cfg` loads.
- **A cvar's number reads as TF2 reads it (B823).** Every number is read the way C's `atof` reads it, and an int is that number cut to a whole one. A word where a number is expected reads as 0, `0x10` reads as 16, and `name 1 2` sets the value `1 2`.
- **`bind`, `unbind` and `unbindall` follow TF2's rules (B823).** `bind` acts at exactly three arguments and shows the current bind at two. `unbind` acts at exactly two and empties the binding. `unbindall` keeps Escape and the console key. Escape always binds `cancelselect`, and `unbind` refuses it. A key bound to `toggle sv_cheats` now toggles it. A fresh viewer no longer logs cheat reverts that never happened. On the author's TF2 install the log now reports 12 of 79 binds applied (measured 2026-11-24).
- **A bare key can run any menu action, and play/pause can be bound (B825).** TF2 runs every bound key through its console. A menu action bound to a bare letter did nothing, because Windows refuses a bare letter as a menu shortcut, and a key bound to `demo_togglepause` did nothing at all. Every one-shot a key, an alias or a mouse button runs is now performed: camera mode, first and third person, the resets, screenshot and play/pause by the viewer itself, and every other menu action by clicking its item. The auto-repeat of a held CTRL or ALT chord bound to camera mode, first or third person, the resets, screenshot or play/pause runs nothing; a chord on a menu shortcut still repeats (B827, in *Known gaps*). The Escape key leaves full screen whatever the viewer's own key table gives it, and so does Shift+Escape.
- **The keys the viewer shows follow your binds, even ones made while it runs (B821).** A bind or alias run by a key or the console now reaches the menu's shortcut keys, the viewer's own key checks and the HUD's `%command%` key hints, as TF2's one bind table does. The menu registers only keys Windows accepts as shortcuts and names the rest in the log.
- **A config's saved cvars reach the settings, and the order is TF2's (B816, B811).** TF2 runs `config.cfg`, then `autoexec.cfg`, then the command line. The viewer's own saved settings now take `config.cfg`'s place (D264, the owner's choice): `config_default.cfg` and `config.cfg` keep their cvars below your saved settings, while `autoexec.cfg` and the command line reach them. A cvar typed in a config now reaches the settings, as one set at run time does. A cheat cvar on the command line, such as `+mat_wireframe 1`, now runs after your configs, so an `sv_cheats 1` in `autoexec.cfg` admits it. A replicated cheat is refused on the line. `--like` turns cheats on first when its sidecar holds a client cheat.
- **The launch line runs every `+command` as TF2's does (B824).** Each `+name` takes the one argument after it as its value, and none when that argument starts with `+` or `-`. So `+exec my.cfg`, `+alias` and `+toggle cl_showfps` now run, a `+quit` at the end of the line is no longer taken for a demo, and `+mat_picmip -1` sets nothing instead of -1. A lone `+` is a command with an empty name. A refused cheat's line still runs the rest of its statements, and a `//` starts a comment only outside quotes. A quote inside a setting's value is kept when the viewer stores it, as the console keeps it, and a viewer setting given in quotes on the command line drops its opening quote, and its closing one if an opening one was dropped, as a console set does (B831). For a negative value use the new `--set <cvar> <value>`, which takes the value whole. A `--like` sidecar is untrusted text, so it now sets its cvars through `--set`, which accepts a declared cvar only and refuses a value that would break its quotes or start a new line.
- **A config's UTF-8 byte order mark stays stripped, above Valve (B822, D265).** TF2 reads the mark as part of the first line, and the first command fails with `Unknown command`. The viewer keeps removing it, so a config saved by an editor that adds one does not break. This is listed in `docs/ABOVE-VALVE.md`.
- **`mat_wireframe` draws the map as TF2 does (B803, B808).** The world's brushes and brush entities (doors, `func_brush`) draw solid with their own materials and then with the wireframe over them, as TF2 does, and a face's outline is culled by its own stored plane, where the viewer derived a plane from the face's triangles. A model forced to another material, such as a gold corpse, now draws solid with that material, as TF2 does. Without a TF2 install, `mat_wireframe` now draws too: the viewer carries its own copies of the five wireframe materials TF2 ships, and uses them only when the game's files are missing (B833, above Valve).
- **A lost graphics device reloads the demo's precache (B814).** After the device is lost and the map is read again, the demo's models, sounds and corpse record are precached again, and the demo's sound schedule is kept. A looping sound that was playing can still end at the reload (see *Known gaps*, B819). No lost device was provoked in testing.

## Changes in 0.1.0-beta.70

None of these changes was verified by looking against a TF2 frame. Each follows TF2's published source or its binaries, read by disassembly, and is held by tests. Each merge in this release passed the merge gate: all twelve test assemblies with no failures, then the UI suite with none failed (93 passed of 93, or 84 passed and 9 skipped where the skipped tests' local specimens were absent). The last merge's gate (B779) passed all twelve assemblies (core 3171, cli 75, logging 37, fonts 6, animation 5455, scene 5344, audio 672, presentation 1760, content 2178, corpus 273, rendering 1743, viewer 187) and the UI suite at 84 passed, 9 skipped, 0 failed of 93.

- **A model panel's face moves, as in TF2 (B779, B812).** The HUD's model panels — the spectator HUD's class portrait, the match doors and round sign, the freeze panel's and spectator bar's item panels — drew their model's face unflexed. Each now flexes the face with the weights its own draw computes, as TF2's panel draw does, so a class portrait's face takes the shape TF2's draw would give it. A panel now also loads its model when it asks for it, and every model a HUD panel can ask for is on the level's preload; before, the round sign, the match doors and a class's stock weapon shown when no carried item can be held could be missing (B812). Loads are now read one at a time, and a scrub or window change during a map load waits for it.

- **`mat_wireframe` is TF2's cheat setting, and a model now draws TF2's own wireframe (B788, B791).** A `mat_wireframe 1` in a config, on a bound key or on the command line is refused while `sv_cheats` is 0, as in TF2, and the log prints TF2's line; put `+sv_cheats 1` first, for example `tf2demoview <demo> +sv_cheats 1 +mat_wireframe 1`. Before, a config's line set nothing, and a bound key fell through to the viewer's own switch, so it toggled wireframe whatever `sv_cheats` said. The menu item and the default `CTRL+w` key still work without cheats, `sv_cheats 0` now clears a wireframe a config set as well as the menu's, and the viewer's own settings file keeps its value between runs. Under it, players, weapons and props draw the studio render's own wireframe material: flat cyan edges, unlit, with no fog and no depth test, so they show through walls. A model with a forced material, such as a gold corpse, keeps that material. The map's brushwork and doors still draw their own materials in wireframe fill (see *Known gaps*).
- **Nine more settings take effect as you set them (B790).** `r_lightmap_bicubic`, `mat_disable_bloom`, `r_shader_srgb`, `cl_drawmonitors`, `mat_force_tonemap_scale`, `cl_drawhud`, `r_3dsky`, `cl_detaildist` and `cl_detailfade` were handed to the picture once, when it was built, so a set made while a demo played changed nothing until the next load. Set in your config, at the console, in an exec'd cfg or on a key, each now reaches the picture at once, as in TF2, and the log names it. A live `cl_detaildist` or `cl_detailfade` still stays under a map's own cap and survives the next level load (see *Known gaps*).
- **A bullet's impact sounds and marks the surface as TF2's does (B796, B797).** A server's bullet that hits a static prop — a crate, a barrel, a sign — now makes the prop's impact sound and leaves its decal; the viewer dropped it. An impact TF2's own test refuses now makes no sound and leaves no mark either: that is one whose damage bits numerically equal the struck entity's team number, which for a plain bullet is RED's 2, and a disguised player's disguise team is asked too. A server impact that names no surface of its own sounds as the surface it hit, as TF2's does.
- **An impact takes its random numbers in TF2's order (B785, B786).** TF2 draws the ricochet's 1-to-10 number for every impact it accepts and only then tests whether the damage was a bullet; the viewer tested first, so a non-bullet hit's sound started one number early and could play a different wave, volume and pitch. A tracer's whiz also no longer clears a wave of `Bullets.DefaultNearmiss`, which TF2's never does. The numbers are still the viewer's own: no demo records TF2's (B503).
- **A HUD sound repeats between runs, and two sounds no longer share a stream (B784, B787).** A HUD sound's numbers were seeded from a hash .NET changes every launch, so the same demo sounded different each time, and every later sound of that script could be dealt a different wave; the seed is the name's stable hash now. An entity's sound at an entity of 64 or more shared its stream with another entity's at a later tick, and could share a patch record, so one's stop silenced the other's change; the tick and the entity now key one stream each. Every draw moves from beta.69's, and all of them remain the viewer's own (B503).
- **A sound whose script the level does not declare now plays nothing (B789).** TF2's emitter draws and plays nothing for a name no loaded script declares; the viewer played it with the wave and values its producer had drawn against another level's catalog. A change of such a sound no longer starts one of its own, and its stop no longer names the producer's wave, which could silence another voice playing it. The log says at debug level which script was missing.
- **A landing's sounds start and move at the landing's tick (B793).** When a landing's frame also read an earlier batch of sounds, the landing kept that batch's tick, so its own sounds started at the wrong moment and were placed where entities stood then. They now start and follow at the landing's tick.
- **A cvar typed in capitals now works, as at TF2's console (B791).** `CL_SHOWFPS 1` in a config, a bind or the console set nothing; a typed name is now found in any case and stored under the name TF2 uses, and `+DEMO_TIMESCALE 8` on the command line works like the lower-case one. This is every client cvar, not only the cheats. A key bound to `sv_cheats` also takes the key from a viewer default now, where it lost it.

## Changes in 0.1.0-beta.69

None of these changes was verified by looking against a TF2 frame. Each follows TF2's published source or its binaries, read by disassembly, and is held by tests. Each merge in this release passed the merge gate: all 12 test assemblies with no failures, then 93 of 93 UI tests. The last gate before this release (B782): core 3166, cli 75, logging 37, fonts 5, animation 5455, scene 5270, audio 672, presentation 1662, content 2176, corpus 273, rendering 1725, viewer 186.

- **A point-of-view demo's spectator bar shows a tip, and training and coaching demos follow TF2 (B733).** In a recording made by a player, the bar's tip line now reads one of TF2's shipped tips, chosen from the class the recorder asked to play, as TF2's tip list does. In a training session the class label is empty, as in TF2. In a coaching demo the bar uses TF2's coach layout (`SpectatorCoach.res`) and shows the student's name, health, key hints and distance in meters. The student's Steam avatar is not shown, since a demo cannot carry it. Which random tip appears cannot match TF2's: TF2 draws from a global random stream that no demo records. No demo in our collection is a coaching demo, so that part is tested on synthetic data only. The test on a real recording reads a shipped tip on a point-of-view demo.
- **Random integers match TF2's library (B733).** The viewer's `RandomInt` now follows TF2's own: no number is drawn for a range of one value, and a number too large to divide evenly is refused and drawn again. 2,100 calls were compared equal against TF2's shipped library.
- **Soundscript waves are dealt and drawn when the sound plays, as TF2 does (B782).** A sound script with several waves picks one when the sound plays, from the waves still unused, and the volume, pitch, wave and sound level are drawn in TF2's order at that moment. When one wave is left, TF2 draws no number for the wave and neither does the viewer now, and a number it refuses is drawn again. Before, the viewer drew one number when it built the sound and took it modulo the waves left. A level change now stops the sound patches it forgets, such as a looping scrape or a medigun's heal loop, by name, as TF2 does when a level ends. On `cp_process_f12` all 2,629 explosions play one three-wave script with fixed volume, pitch and sound level, so every value this change moves is the same there either way. The random numbers are still the viewer's own, not TF2's (see *Known gaps*, B503).
- **Faces follow TF2's eye and teeth shaders more closely (B725).** No TF2 model uses the Eyes shader, and only Half-Life 2's models use the Teeth materials that carry a mouth flag, so the Eyes and `teeth_bump` changes affect only models from other games.
  - A face seen through water takes the water fog, as TF2's eye, teeth and Eyes shaders do.
  - Only a Teeth material that carries the mouth flag takes the mouth's opening, as in TF2.
  - The eyes' look-at target is one value shared by every face, as in TF2: a worn item on a player with flex controls sets none, a model panel's model with no flex controls sets none, and a corpse uses its player's target while that player is dead, a dormant player included.
  - The HUD's three model panels draw their model's mouth.
  - `teeth_bump`, a Half-Life 2 material, is lit per pixel as TF2's shader does it.
  - The Eyes shader's glint is drawn. By default it is the glint TF2 renders on the GPU (the viewer computes it on the CPU to the same values, apart from a rare rounding tie); `r_glint_procedural 1` (default 0, set in your config) selects TF2's other glint instead, the one TF2 makes on the CPU with that setting, and `r_glint_alwaysdraw 1` (default 0) draws it on every eye however small, instead of skipping an eye under 20 pixels. Both are read from your config and from the command line, and a change made while a demo plays reaches the picture. No TF2 model names an Eyes material, so these change no TF2 player.
  - Under `mat_wireframe`, the Eyes glint is skipped, as TF2 does; the rest of the wireframe is still not TF2's (see *Known gaps*).
- **Other changes since beta.68:** two more face-shader behaviors were checked against TF2 and need no change: the shaders take no static light from a color mesh, and EyeRefract's packed binormal reads the same value as ours (B725).

## Changes in 0.1.0-beta.68

None of these changes was verified by looking against a TF2 frame. Each follows TF2's source and is held by tests, some of them on real recordings. Each merge in this release passed the merge gate: all 12 test assemblies with no failures, then 93 of 93 UI tests.

- **A player's team comes from the player's own entity (B65).** One player on BLU could be drawn in the RED skin. TF2 reads a player's team from the player's own entity, while the viewer took it first from the scoreboard's copy, which the server refreshes only every 0.1 seconds and which can read 0. The viewer now uses the entity's team and falls back to the scoreboard only for a player whose entity sent none. On `rgl-pug-2026-08-10-pov` one BLU player drew red for three ticks, and on `demostf-pl_upward_f12-1491354` all 18 players kept their old team's colors for six ticks after the halftime swap. The overhead markers and the recorder's own team read the team the same way.
- **An ubercharged player draws in the invulnerable skin, and a server can force a skin (B776).** TF2 adds two to the skin number of an invulnerable player; the viewer drew the normal team skin. A player whose invulnerability is set to stay hidden unless damaged shows the invulnerable skin only for two seconds after taking damage, as in TF2. An ubercharged disguised spy no longer draws the disguise mask. A server plugin can also force a player's skin, and a demo carries that setting. A forced skin now wins over every other rule, as in TF2.
- **Worn items and their particle effects follow TF2 (B69).**
  - An item with one root bone that matches nothing on the wearer, such as the spellbook, no longer lands at the wearer's feet. TF2 places it from the middle of the wearer's hull, and the viewer now does the same. A worn item on a corpse and a sapper stand where TF2 puts them, a sapper at its building instead of at the build point. Worn items are lit from the wearer's middle, as in TF2.
  - Unusual and other particle effects on worn items and weapons are drawn. While the demo stops updating a player, the player's item effects stop, as in TF2, and are made again when the player returns. An unusual that TF2 places on the head follows the head. A weapon's extra pieces hold the weapon's effects when it has any, and in first person a weapon's effects sit where the first-person weapon is drawn. A stopped effect is removed at once, and a seek to a moment with an effect running builds it.
- **Animated props pick their frame as TF2 does (B60).** A one-shot animation was drawn up to one frame ahead because the viewer rounded the frame where TF2 truncates it. A looping animation blended its last interval back to its first frame, where TF2 blends toward its last frame. Both now follow TF2's arithmetic.
- **The small ammo pack's pause is not a bug (B60).** The pack stands still for a tenth of a second once per three-second turn. Valve's own model does it: its second frame repeats its first, so one interval of each turn has no motion, and TF2 plays the same pause, so the viewer keeps it.

## Changes in 0.1.0-beta.67

Gate for this release (every test executed, 0 failed): core 3125, cli 75, logging 37, fonts 5, animation 5450, scene 4931, audio 671, presentation 1586, content 2172, corpus 267, rendering 1689, viewer 183; the UI suite at 93 counted as 93 passed, 0 skipped and 0 failed.
None of these changes was verified by looking against a TF2 frame, except the war-painted launcher on the freeze panel (B754), compared with TF2's own panel.

- **Demos recorded by a player connected to a SourceTV relay now play as SourceTV, with a free camera (B775).** The PC Gamer 2008 tournament demos (`pcgs_4k-vs-tcm-28092008-badlands-srctv` and `pcgs_tcm-vs-crack-28092008-badlands-srctv`) were taken for point-of-view demos: the camera was stuck at one fixed point (the centre of `cp_badlands`) and the free and chase cameras were refused. Such a client writes its own view into the demo, (0, 0, 50) in all 29,059 packets of the first one, and the viewer treated any non-zero view as a recording of what the recorder saw. They now play as SourceTV: the free camera, the chase camera and first person of any player all work, on every protocol, because TF2 decides by the SourceTV flag in the server info and not by the recorded view. First person sits at the player you are watching, not at the relay's view. Tests on both demos read the camera refusal and the first-person eye; the picture was not compared with TF2.
- **Weapons and HUD item panels in war paints (B754, B751, B755, B756, B757, B758, B759, B760).**
  - A weapon with a war paint is drawn in its paint, as TF2 draws it: the paint kit's pattern, colors and stickers are composited on the GPU and bound as the weapon's texture. Its name, grade and collection are read, and the item panels color a war-painted name by its grade. One painted launcher on the freeze panel of `rgl-pug-2026-08-10-pov` matched TF2's own panel in pattern, colors, sticker placement and name color.
  - The freeze panel and the spectator GUI now have TF2's item panel: the killer's non-stock weapon or powerup, and the items of the player you are spectating (refreshed every eight seconds and when you change target). An owned item reads no string attributes, as in TF2, so its meter label and minimum-mode offset come from the slot's defaults.
  - The HUD names an item the two ways TF2 does, and a demo item is named at normal quality.
- **The freeze panel is TF2's (B748, B738, B752, B753).** It is built from the installed `FreezePanel_Basic.res`, shows the killer over the freeze cam, and its nemesis line is read. The freeze frame is held in place of the 3D view, and a `--shot` taken inside a held freeze frame takes it instead of waiting forever. The callouts to the recorder's gibs and ragdoll exist, but TF2's stock `FreezePanelCallout.res` hides every control, so only a custom HUD shows them.
- **A POV recorder's observer cameras are TF2's, and so are the SourceTV cameras' targets (B745, B747, B746).** The death cam, freeze cam, chase, in-eye and roaming views of a point-of-view recording are TF2's own. The SourceTV chase and in-eye cameras follow their target as it is drawn, interpolated while playing. A dead target is orbited at his first gib, and a decapitated recorder's death cam looks out of his own head.
- **Decapitation, gibs and custom models (B762, B746, B763, B765, B766, B767, B768).**
  - A decapitated corpse throws its class's head as a simulated piece and draws its body with the head gone, with TF2's decapitation sound and blood; a guitar smash scales the neck.
  - A player with a custom model is drawn as that model, at its offset and angles, dies as it and breaks into its pieces; the recorder is hidden from himself but keeps his cosmetics; the overhead icons are built. A robot's model is loaded.
  - A ghost is drawn as the ghost with its enlarged head, bare-handed. A spy disguised as a dispenser, crouched on a held ground entity, is drawn as the dispenser in the other team's skin, and his gibs break from the model he was drawn as. A player's ground entity is now the handle the client holds.
- **Wearables and weapons follow TF2's draw rules (B769, B770, B771, B772).** A control-stunned player's weapon is not drawn. A wearable tied to a weapon draws with that weapon. A viewmodel wearable draws on the viewmodel, never in the world, and a monitor view answers the vision filter.
- **The fog and the soundscape are the local player's (B544).** They were taken from whichever player the entity walk reached. They now follow the recorder, or the SourceTV client's own entity.
- **The HUD's panels tick as TF2's do (B774, B709).** The HUD's tick list runs tail to head, each panel on TF2's interval, so the team bar and the unlock countdown tick on schedule and the item effect meter ticks while hidden. The flag, payload, robot destruction, training and Pass Time panels tick on TF2's intervals whether or not they are shown. A capture pulse's defender delay is fixed when the pulse starts, so a jump no longer changes it.
- **`mat_bumpmap` and `mat_phong` changes reload the models (B720).** As in TF2, a change reloads every model: its bump flag is decided again, its decals are removed and the static props' color meshes are rebuilt, whether it came from your config, a key, the console, `exec` or the menu. A non-skin model's environment map and a world face's bump-less `$normalmapalphaenvmapmask` now follow TF2's shader.
- **`+mat_specular` and `+mat_fullbright` on the command line now take effect (B671).** They were logged and drew nothing because the session held no device when they arrived. A key or the console now takes the menu's route, and the menu records both as ConVars.
- **Animation is closer to TF2's.**
  - A frame pair is TF2's: one section, one walk, blended per track (B620). Each corner of a blend grid finds its own frame, and real-time and gesture sampling follow (B742, B743). The frame blend, slerp and lock weights are TF2's (B614, B629, B630, B628), and a lock whose end bone the build leaves out is not taken.
  - The main sequence is composed onto the bind as TF2 does it (B740), and a sequence flagged to blend in world space does so (B741). A remapped pose is seeded through the base's bones (B621), and a gesture is translated once, with the weapon it started under (B619).
  - No IK rule is solved on a ragdoll (B616) or a NextBot (B739), and a scaled model keeps its lock brackets (B623).
  - A paused viewer poses every frame, so jiggle bones keep moving on real time (B744, B615). Between ticks a player's eye angles interpolate and his feet turn once a frame from his drawn eyes (B749, B750).
- **Particles, sprites and monitors (B734, B736, B737).** Sprites, trails, ropes and impact emitters are sorted with the other translucent things in the main view and in the sky, water and monitor views. Client-side effects such as tracers and impact glows age once per view that draws them, and every active camera screen renders its monitor view.
- **Other changes since beta.66:** a zeroed light-cache entry in a shadow draw is closed as TF2's own behavior (B735), the report of the mid capture point vanishing (B74) and the render pre-pass report (B673) are closed with regression tests, and attribute de-duplication and matrix concatenation follow TF2's order of operations (B612).
- **Behind the scenes.** A piped UI-suite run keeps its whole output in a file, a corpus test run uses the committed collection unless a full run is asked for, and the item panel's color, label, icon and image branches are covered by tests (B759).

## Changes in 0.1.0-beta.66

Gate for this release (every test executed, 0 failed): core 2973, cli 75, logging 37, fonts 5, animation 5411, scene 4437, audio 671, presentation 1532, content 2101, corpus 248, rendering 1664, viewer 183; the UI suite at 93 counted as 93 passed, 0 skipped and 0 failed.
None of these changes was verified by looking against a TF2 frame, except the black player models (B735), checked by viewer screenshot before and after.

- **Player models are no longer drawn solid black after you switch the spectated player while paused (B735).** Paused on `z1800.dem` at tick 20000, pressing Space for first person and MOUSE1 to switch target drew the players newly in view black until you pressed Play. Drawing a player's shadow was wrongly starting that player's light history from zero. As in TF2, a shadow draw no longer touches a model's lighting, so the players are lit at once. A screenshot of the same steps on the fixed build shows them lit.
- **Sound now pans per ear, as TF2's headphone setting does (B724).** TF2 opens its sound device as headphones by default, and the viewer now uses its panning law, with each ear its own volume that ramps on its own, instead of a simple left-right balance. A sound at the view entity's own position plays 12 units ahead in both ears, and a sound turns mono (both ears the same) inside its model's radius. A map's ambient soundscape loop is 0.9 in each ear, as in TF2.
- **Every sound follows its entity every frame, and every one can be changed (B724, B731).** A sound's volume and pan are worked out again each frame from where its entity is now, not only for loops. A soundscape loop and a proximity voice are re-spatialised each frame too, so a hum you walk around moves across your ears.
- **`snd_surround_speakers 2` pans as two speakers, as in TF2 (B724).** The default (-1) stays headphones. A sound carrying TF2's `SND_SPEAKER` flag (from a map microphone) is carried through and left out of the ears' sum, and a speaker sound that loops is refused, as in TF2. Music (soundlevel 0) is summed to both ears at 1.8, and a local weapon sound is 2 dB louder, as in TF2. No demo in our collection carries a speaker sound: none of 352,278 sounds in 25 demos did (docs/RISKS.md, B724).
- **There are now 64 dynamic and 64 static sound channels, and a new sound steals one as TF2 does (B730).** Past 128 voices a new sound used to be refused; now TF2's own channel pick runs: a source's own busy channel, voice and stream channels never stolen, the quietest of five copies of one sound stolen first, then the first free channel. `voice_steal` is read from your config. Map soundscape loops take static channels, as in TF2.
- **Sounds with a start delay now wait, and a loop that starts again is left playing (B732).** A sound the server times ahead or behind now starts at that moment, and one that starts part-way in plays from there. `snd_delay_sound_shift` is a setting. Before, every sound started at its own tick, and a loop started again on the same source was restarted.
- **Voice chat in a demo now behaves as in TF2 (B549).**
  - The HUD lists who is speaking, newest at the end, with a team-colored row and the voice icon, as TF2's voice status panel does.
  - A speaking player has the white speaking label above their head, in TF2's red and blue icons, drawn after the effects and before the viewmodels. `mp_show_voice_icons` is read.
  - Every other sound is turned down while anyone speaks, as TF2's `voice_overdrive` does (halved by default, over 0.4 s). A new voice-init message in the demo stops every voice at once, and jumping ahead does not snap the lowering.
  - `cl_voice_filter` is now read: voice is dropped from any speaker whose name does not contain it (the match is case-sensitive, as in TF2). Changing it silences what the old setting started.
- **Particle effects are now sorted with other translucent things (B734).** Each particle effect used to be drawn after all the translucent models. As in TF2, each effect is its own translucent object, sorted back to front with the others in the main view, and the sky, water and monitor views now do the same in their own walks. The translucent and particle passes took 0.193 ms of render thread time on `f12` at tick 30000, against 0.149 ms before (docs/measurements/2026-11-14-b734-particle-interleave.md). Impacts, sparks, sprites, strips and beams are still drawn after the walk (see *Known gaps*).
- **The spectator bar names the demo's map and shows its keys (B733).** The stock spectator bar used to read the placeholder `map: cp_bridge`, `%tip%` and `Press [ %changeteam% ]`. It now shows the demo's own map, as on `cp_process_f12` ("Map: PROCESS F12"), TF2's SourceTV tip every 10 seconds, and the key bound to each action from your config, such as `[SPACE]`, `[MOUSE1]` and `[ALT]` for Auto Director.
- **The spectator target ID shows health, and control points paint over the bar (B546).** The in-eye target's health number appears ("150 : GUMMO" on `f12`), and the control-point icons are no longer covered by the stock bottom bar.
- **A model with no meshes draws nothing, not TF2's ERROR model (B158).** The winner-stage camera rig on `cp_process_f12` (`comp_stage_cam.mdl`) declares no meshes and used to be replaced by the ERROR model. 7 models in TF2's files declare none.
- **The load says more when the map is missing (B556), and the log reports the decode (B613).** The status bar keeps the reason a map is missing instead of a bare "map not found". While a demo decodes, the log writes a line at each tenth, naming the demo, with the seconds elapsed; on `f12` the longest gap in the log was 20.2 s, where the decode used to be silent for 252.4 s (docs/measurements/2026-11-13-b613-load-phases.md). The decode itself is not faster. A UI test that is refused a click or key now names who holds the foreground (B230).
- **A POV recorder's eyes look along its view, and a dormant player is still looked at (B725).** The recorder's eyes follow its view angles and sit at its eye height, and a player out of view is still found by the eyes' look-at. The Eyes, EyeRefract and Teeth shaders draw as TF2's do.
- **A reused entity slot starts fresh (B727).** A rocket, sticky bomb or ammo pack that takes a slot, and a player who reconnects into one, no longer carries the old occupant's pose, animation queue, shadow or minigun spin.
- **A rewind rebuilds entity state over several frames (B727, D257).** A jump back rebuilt the 133 ticks before its target in one call, a median of 231 to 274 ms on `f12` (docs/measurements/2026-11-13-b727-rewind-rebuild-cost.md). It is now spread over drawn frames, so a drag of the scrub bar no longer stalls on each event.
- **Animation cycles match TF2 (B726, B729).** A server-animated entity's cycle is used as received, not clamped, and a child hung on a parent's attachment now stands on the parent's state of the same frame whatever the list order.
- **Environment-map masks and material flags are read as TF2 reads them (B720, B728).** A world face's `$envmapmask` is sampled at its own coordinate (38 shipped world materials), a model's mask is sampled (122 shipped model materials), and `mat_specular 0` takes reflections away only where TF2 does. A material flag such as `$nocull` is read as TF2 reads it, and a value that is no clean number no longer rejects the whole material: 8 shipped materials were refused before.
- **Other changes since beta.65:** `mat_phong 0` removes the skin shader's half-Lambert (B720), a model's directional light sits 10000 units from its lighting origin (B721), a vertex-lit model material is lit per vertex (B722), a render-to-texture shadow redraws when the posed cycle changes (B723), 3D views take Direct3D 9's pixel centre (B686), a VGUI texture is sampled half a texel in (B553), `r_lightmap_bicubic` and `r_ambientboost` are read (B679, B672), and the brush clip follows the engine's tree walk (B681). A jump now skips sound as the engine's demo skip does (B550).
- **Behind the scenes.** The decode allocates less: the timeline build on `f12` allocated 30,182 MB before and 8,026 MB after (73% less, frames, tracks and players unchanged), and the retained checkpoint heap fell from 1,255.9 MB to 758.0 MB (docs/measurements/2026-11-14-f12-decode-allocation.md, docs/measurements/2026-11-14-f12-checkpoint-reading-list.md). The project's editor hooks run through one dispatcher.

## Changes in 0.1.0-beta.65

Gate for this release (every test executed, 0 failed): core 2934, cli 75, logging 37, fonts 5, animation 5410, scene 4123, audio 383, presentation 1434, content 2039, corpus 244, rendering 1583, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
None of these changes was verified by looking against a TF2 frame. One was checked in TF2 itself: pausing a demo freezes every particle, which the viewer already does.

- **Parts of a particle effect that TF2 starts after a delay now wait for it (B564).** 114 of TF2's 9,290 child effects carry a start delay, all of them unusual-hat and taunt effects such as ocean swirl, autumn breeze and electropulse. Before, they all started at once. They now start after their delay, as in TF2.
- **A sound named as a plain .wav or .mp3 file now plays (B569).** When an animation or the HUD names a sound by its file name instead of a sound script, the viewer plays that file, as in TF2. Stock TF2 class animations use none, so this mostly matters for community models.
- **Static props no longer animate (B560).** A static prop (the props that are part of a map) stands still, as in TF2. Every static prop on TF2's own 239 maps is a single-bone model, so nothing changes there.
- **The three remaining surface sound keys are read (B563).** Break, strain and rolling sounds are read and loaded with the other seven, as TF2 does. Nothing you hear changes.
- **Behind the scenes.** Loading a demo no longer hands the game install to the frame from a background thread (B603), and a rocket's trail track is found once rather than every frame (B588).

## Changes in 0.1.0-beta.64

Gate for this release (every test executed, 0 failed): core 2934, cli 75, logging 37, fonts 5, animation 5409, scene 4118, audio 383, presentation 1420, content 2031, corpus 244, rendering 1583, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
None of these changes was verified by looking: no viewer capture was taken beside a TF2 frame.

- **Water reflections and refraction now draw their own props, effects and translucent world (B711).** Each water view works out for itself what it can see and draws its own models, particles, sprites, ropes, beams, sprite trails, detail props (grass and the like), shadows and translucent surfaces, and its own glows. A reflection used to show the main camera's list, so things outside your view, or seen differently from the mirrored camera, were missing or drawn from the wrong eye. As in TF2, a prop's fade is measured from the view that draws it.
- **A camera screen (monitor) draws its own scene (B711).** The picture on a `point_camera` screen now has its own water views, props, effects, sprites, ropes, detail props, shadows, glows and translucent world, as in TF2, and a camera that is under water lends the main screen its under-water tint.
- **The 3D skybox draws its own effects and translucent world (B711).** The sky view now draws its own particles, sprites, ropes, glows, translucent surfaces, overlays and water sides instead of borrowing the main view's, and anything it draws fades from the sky camera's eye.
- **Every active camera screen renders, not just one (B715).** A map with several `point_camera` entities now draws each active one, in TF2's order, as `DrawMonitors` does. A map with two cameras was not captured, and none in our collection is known to have two.
- **Glows and entity fades are worked out per view (B716).** A glow (a sun or lamp flare) is read and re-issued view by view, so a flare seen in a monitor and in the main view no longer shares one answer, and each view fades entities from its own eye.
- **Entities fade by screen size, as in TF2 (B717).** An entity that is small on screen fades out, the smaller of the distance fade and the screen-size fade, as TF2 does for any model. `r_screenfademinsize` and `r_screenfademaxsize` are read from your config and also fade static props. TF2 marks both as cheat cvars, so they need `sv_cheats 1` (see the next item).
- **Cheat cvars need `sv_cheats 1`, as in TF2 (B718).** A cvar TF2 marks as a cheat, such as `cl_drawhud`, `mat_fullbright` or `r_screenfademinsize`, is now refused from a config, the console or the command line while `sv_cheats` is `0`, with TF2's own message in the log. Put `+sv_cheats 1` before it, for example `+sv_cheats 1 +cl_drawhud 0`. Setting `sv_cheats` back to `0` returns them to their defaults. The viewer's own keys and menus still set them.
- **A texture that is missing is TF2's error texture (B713, B714).** The magenta-and-black chequer is now TF2's own, twice as fine as before (check size 4, not 8), and its black squares are half transparent as in TF2. It is what every missing texture slot binds (detail, bump map, mask and the rest), and a material that does not load is TF2's error material, drawn unlit. A material that loads but has no base texture draws white, as in TF2. A model looks no further once one material file loads.
- **A material marked `$translucent` over a texture with no alpha now draws opaque (B713).** TF2 blends such a material only when its texture has alpha; the viewer blended every one.
- **The under-water overlay is TF2's (B660, B661).** An overlay material that fails to load draws as the error material, and one that is not a refract material draws as a plain rectangle, as in TF2.
- **Sprites ramp their size and brightness, and attached sprites follow their entity.** A sprite whose scale or brightness changes now eases to the new value over the time the server sends, as TF2's does. A sprite attached to an entity is placed by that entity, as in TF2. A sprite on a viewmodel is not drawn in a water reflection, as in TF2.
- **A jump to a tick rebuilds particles on worker threads (B708).** The landing's particle time fell from 592 and 656 ms to 365 and 417 ms, and the landing frame from 1,140 and 1,237 ms to 763 and 979 ms, on `z1800.dem` at tick 20000, two alternated pairs on one machine (docs/measurements/2026-11-08-landing-replay-on-workers.md). The wait is shorter, not gone: one effect's replay is still sequential.
- Behind the scenes, corpse physics allocates less each step: 0.88 to 0.78 MB and 0.86 to 0.73 MB a frame in steady playback, two pairs (docs/measurements/2026-11-08-ivp-scratch-reuse.md); nothing visible changes.

## Changes in 0.1.0-beta.63

Gate for this release (every test executed, 0 failed): core 2923, cli 75, logging 37, fonts 5, animation 5396, scene 4028, audio 383, presentation 1396, content 2006, corpus 244, rendering 1538, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
One pair was compared by looking: f12 in-eye on Beleleu, the viewer at tick 6652 beside TF2 at its demo-UI tick 6662. TF2's demo UI runs about ten ticks ahead of the players it draws, so these are the same moment. Both show the demoman on the ledge, the scout firing, and the scout's shaped shadow stretching down and to the right across the grating. Nothing else here was verified by looking against TF2: the blob, corpses, the monitor, sky and reflection views, and the settings.

- **Shadows past the limit become TF2's soft round blob, not nothing (B702).** When more shadows are wanted than `r_shadowmaxrendered` allows, or the shadow texture has no room left, the rest are drawn as the round blob (`decals/simpleshadow`) instead of disappearing. The limit is now read from your config (default 32; the owner's TF2 config sets 160).
- **`r_shadowrendertotexture 0` no longer turns shadows off.** As in TF2, every shadow becomes the simple blob, cast straight down. `cl_blobbyshadows 1` (read from your config, default 0) makes players cast the blob from their collision box, straight down. beta.61's note that `0` turns the shadows off was wrong.
- **`r_shadows 0` now turns every shadow off, as in TF2.** The viewer used to ignore it, so a config that sets it (mastercomfig's lower presets do) still showed shadows.
- **Entities the server marks `EF_NOSHADOW` or `EF_NORECEIVESHADOW` now cast or receive no shadow.**
- **Dead bodies and gibs now cast shadows.** A corpse casts from its physics body. Its shadow is redrawn on every physics update while any part of it moves, as in TF2. Once the body comes to rest, the shadow and the corpse's own culling use the body's exact resting box.
- **A corpse comes to rest by the clock, as in TF2.** A body still for five seconds is put to sleep, timed by game time rather than by counting physics steps, and never when the physics has already frozen it.
- **Shadows follow the entity.** They fade with an entity's fade or cloak. Sentries, doors and other animated props are redrawn as they animate. The Halloween bosses switch between the blob and a full shadow by distance, as in TF2; the tank's shadow is always full.
- **Shadows are worked out separately for each view, as TF2 does.** The monitor (camera screen), the 3D skybox, water reflections and the main view each get their own. Moving doors and platforms now show their shadows in water and monitor views too.
- **A jump to a tick poses players the same way every time (B712).** A sequence a player was leaving used to fade in from the moment the viewer noticed the change. After a jump, that could be 99 ticks late, so whichever pose the last skipped frame showed could freeze on screen, and two launches could differ. As in TF2, the fade now runs from the last time that sequence was current.
- **A water reflection draws the map from its own mirrored camera (B711).** It used to reuse the main view's culled map, so a reflection could miss a ceiling or wall the main camera was not facing. As in TF2, the other water views (refraction, under-water) still share the main view's map.
- Behind the scenes, shadows are redrawn only when something moves and the shadow texture keeps its contents between frames; nothing visible changes.

## Changes in 0.1.0-beta.62

Gate for this release (every test executed, 0 failed): core 2918, cli 75, logging 37, fonts 5, animation 5390, scene 3966, audio 383, presentation 1386, content 2006, corpus 244, rendering 1524, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
None of these changes was verified by looking: no viewer capture was taken beside a TF2 frame.

- **Shadows now fall on doors, platforms and other moving brush pieces (B702).** Brush entities (doors, platforms, `func_brush`) receive the render-to-texture shadow as well as the world, through Valve's own receiver cull. **Static props (crates, barrels) and other models take no such shadow, and that is TF2's behavior:** the engine's model-shadow pass draws no mesh on a model (docs/findings/107-render-to-texture-shadows.md). beta.61's note that props were a gap was wrong.
- **A cut-out caster now casts by its texture's alpha.** A shadow caster with an alpha-tested material (a cut-out material) used to cast solid; it now casts the shape its texture's alpha leaves, as TF2 does.
- **A shadow's caster is drawn at its shadow level of detail.** As in TF2, a player casts from LOD 6 (1421 triangles for the scout, against 7814 at full detail), so shadow outlines match TF2's.

## Changes in 0.1.0-beta.61

Gate for this release (every test executed, 0 failed): core 2918, cli 75, logging 37, fonts 5, animation 5390, scene 3945, audio 383, presentation 1386, content 1998, corpus 244, rendering 1520, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
The cost figure is from the viewer's Debug build with `--measure 20` on `cp_process_f12` (`f12.dem`, `--tick 5970 --first-person`, `+fps_max 0`, window off screen), one run with shadows on and one off. The picture was looked at with `--shot` at tick 5970 from above a soldier, with and without `r_shadowrendertotexture`; no TF2 frame was beside it.

- **Players, buildings, projectiles and dropped items now cast shadows (B702).** They are the shaped, render-to-texture shadows TF2 draws with `r_shadowrendertotexture 1`, which TF2's shipped config and most players' configs set. They fall on the map's floors, walls and displacement terrain. The map's `shadow_control` entity sets their direction, color and length, as in TF2. Cost: about 0.7 ms a frame in a busy fight, 162 fps on against 185 off (docs/measurements/2026-11-08-shadows-frame-cost.md).
  - **Setting:** `r_shadowrendertotexture` defaults to `1`. `r_shadowrendertotexture 0` turns the shadows off, as in TF2 (put it in your config or on the command line).
  **Not done:** shadows do not yet fall on doors, platforms and other moving brush pieces, nor on static props such as crates and barrels; see *Known gaps*.

## Changes in 0.1.0-beta.60

Gate for this release (every test executed, 0 failed): core 2915, cli 75, logging 37, fonts 5, animation 5390, scene 3876, audio 383, presentation 1383, content 1984, corpus 244, rendering 1519, viewer 168; the UI suite at 88 counted as 79 passed, 9 skipped and 0 failed.
Frame-rate figures are from the viewer's Debug build with `--measure` on `cp_process_f12` (`f12.dem`, `--tick 5800 --spectate Beleleu`, `+fps_max 0`), in frames per second, second by second. Live TF2 was read off its own `cl_showfps 2` at the ticks it reached. Brightness figures are on `cp_process_f12` at the far camera, the mean of one box against live TF2 at the same camera. HUD changes were looked at with `--shot`, and each says whether a TF2 frame was beside it.

- **The first seconds of a fight are 2 to 3 times faster.** The runtime kept the fight's code in its instrumented (profiling) tier, because it waits for 100 ms with no new code before promoting anything and a fight keeps reaching new code. `tf2demoview.runtimeconfig.json` now sets the call-counting delay to 0. Same binary, alternated, `--measure 8`: the fight ran 36 to 78 fps with the 100 ms delay and 104 to 201 fps with none. Whole-run wall clock was 241 s and 250 s with the delay against 251 s and 231 s without, so load time is unchanged. A 20 s run's steady state is unchanged (188 to 260 fps against 199 to 258) (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  Against live TF2 at the same player (149 fps at tick 5970, 119 fps at tick 6104), the fight is now within about 10 to 25%; it was 2.5 to 3.2 times slower before (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md). Nothing drawn changes. Turning off tiered profiling instead made steady state about 25% worse, so it was not taken (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  **Not done:** the numbers are from one machine and a handful of alternated runs. TF2 still does work every frame that this viewer does not: dynamic shadows and the flashlight (B702), anti-aliasing (B701) and shell casings (B704), so the comparison flatters the viewer.
- **`cl_threaded_bone_setup` now defaults to 1, above Valve's 0 (D248).** TF2 ships it at 0 as a developer-only variable ("currently crashes"). The viewer now poses the frame's models on worker threads before the draw loop starts. Three alternated pairs on the fight: camera pose 0.3 to 0.7 ms lower in every fight second, frame rate 3 to 15% higher (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md). The bones drawn equal a serial run's, held by a test. **To turn it off,** put `cl_threaded_bone_setup 0` in your config or on the command line (docs/ABOVE-VALVE.md; `--help` and the user guide list it). The picture is the same either way.
- **A fight frame builds less garbage and does less work.**
  - **Allocation:** on the fight it fell from 2.61 MB to 2.05 MB a frame, and the garbage collector's pause from 1.01 ms to 0.66 ms; the "before" run was taken under a profiler, so its frame rates are not a paired comparison (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md). Four sources were fixed: studio decal projection, boxed player enumerators, the worn-item schema lookup and a per-frame string rewrite of particle material names.
  - **Beams:** they are now culled the way TF2 collates them, by each beam's own bounds against the world pass's views, rather than all 211 being built; `build/entities/beams` in the fight is 0.69 to 0.83 ms, against 1.0 to 1.3 ms before (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  - **Detail sprites:** they are built only for the leaves in view, as TF2 does; on `f12` at tick 5000 in first person, camera detail went from 0.57 to 0.39 ms and the camera's set-up from 1.44 to 1.24 ms, one A/B pair (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  - **Scrub bar:** its tick is kept instead of asked of the control on every read; the frame went from 7.25 ms to 7.00 and 6.74 ms on a machine under background load (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  - **Beam strips:** a repeated strip list is reused, taking beams from 0.63 to 0.57 ms (docs/measurements/2026-11-06-detail-sprites-visible-leaves.md).
  Drawn output is unchanged for all of these. **Not done:** the sprite and scrub-bar frame figures are single runs and partly noise, so call them small gains.
- **A moving model's light now eases over time, as TF2's does.** The engine averages each cube face and each light slot's color toward the new state each draw (`r_lightaverage`, `r_lightinterp`). A light that left a model fades out instead of vanishing, and past `r_worldlights` a light folds into the cube alone. The viewer used each frame's raw light, so a player walking past a lamp changed brightness in one frame. Through real walks on `cp_process_f12` and `cp_granary` the drawn light follows the engine's recurrence, and with `r_lightaverage 0` each draw is its raw state exactly (docs/RISKS.md, B676). A skip back clears the history, as a reload does in TF2. `r_worldlights` is now honored too. **Not verified by looking:** the easing was checked by numbers only, not against a TF2 capture.
- **The lamps and reflections on `cp_process_f12`'s pipes now match TF2's.** This is the white-pipes patch beta.59 listed as not done.
  - **Surface lights and spotlights:** surface-emitting lights now reach a model. A spotlight that loses a light slot now folds into the cube, taking the fringe without the extra cosine that had made every folded spot too dim. Lights beyond the engine's visibility gate are no longer traced.
  - **Brush-face reflections:** a brush face reflects about its own normal and its own cube. Before, all of them reflected about straight up, and a pane reflected whichever cube the last run bound.
  - **Static props:** a static prop is lit from its handle and no longer asks the light cache for an answer it throws away, which spent the cache's miss budget and evicted entries moving models use. A rolled static prop's lighting point takes its whole rotation.
  - **Result:** at the far camera the patch reads 241.1 against TF2's 241.7 on Vulkan and 228.1 on D3D9, and the upper pipe top 351.4 against 358.1, before 326.5 (docs/measurements/2026-11-03-b669-pipe-traces-live.md).
  **Not done:** a small residue remains on these pipes, and the cube's residual in the bounce is filed (B683).
- **A skip no longer freezes the window for seconds, and a step back is instant again.**
  - **Why:** the viewer used to run a whole skip in one call and answer nothing; on `z1800.dem --tick 20000` that was one drawn frame of 6547 ms, and the longest reply to another program 6491 ms. A skip now spreads over frames as TF2's does, drawing in between: the same seek takes 38 drawn frames, the largest 1155 ms, the longest reply 1258 ms (docs/measurements/2026-11-04-skip-across-frames.md). Corpses stay held through a walk, and decals replay inside it.
  - **Trade:** a seek now plays visibly as a fast-forward and takes about twice as long in all, roughly 6.5 s became 12.7 s on that seek (docs/measurements/2026-11-04-skip-across-frames.md). `--shot`, `--measure` and `TF2VIEW_PLAY_SHOTS` wait for the landing.
  - **Rewind:** beta.53 made every step back read from tick 0. After the opening, a step back shows its tick at once again. TF2 itself reloads to go back; rewind is this viewer's own and is listed in docs/ABOVE-VALVE.md with a test (D246).
  **Not done:** a corpse catch-up can still hold one frame for seconds with no paint or input on the slowest recording (B708).
- **A likely cause of a crash in the renderer's native calls is fixed.** Silk.NET's `ref ComPtr` overloads take an address without pinning it, so a `ref` to a field of a heap object goes stale when a collection moves the object. The viewer now pins those calls, and every render target goes through one by-value bind. CI's access violation in `PSSetConstantBuffers` has this shape, but the viewer itself never reproduced it, so the link is an inference (docs/measurements/2026-11-04-unpinned-comptr.md, B706).
- **More of the match HUD from the demo's own data (B709).** The control-point icons now draw, with their capture flash, swoop, white pulse, unlock countdown, point timer and progress teardrop. So do the team portraits bar, the payload track, cart and status teardrop, the CTF flag panel and its outline animation, robot destruction, the Pass Time panels, the training panel and the arena capture countdown. Several appear only when the demo carries the state.
  - **Beside TF2's frame:** control-point positions, owners and locks match on `cp_process_f12`, and robot destruction's scores and robot icons match on `rd_asteroid_bots` (docs/RISKS.md, the B709 entries).
  - **Other fixes:** the spectator top bar now draws every time on `cp_process_f12` where it sometimes did not; the round counter's plate and dots now appear; the waiting label no longer clips at 1280 by 720; the countdown announcer lines play; and a capture zone whose bounds sit in entity space is now placed by its angles (docs/RISKS.md, the B709 entries).
  **Not done:** the arena, Pass Time, training, CTF-carry and payload-hill states are held by hand-built tests and not compared with TF2. Mann vs. Machine, special delivery, power-up and vcd scenes are parked until a specimen exists (D247).

## Changes in 0.1.0-beta.59

Gate for this release (every test executed, 0 failed): core 2737, cli 75, logging 37, fonts 5, animation 5390, scene 3488, audio 383, presentation 1334, content 1917, corpus 242, rendering 1477, viewer 163; the UI suite at 84 counted as 76 passed, 8 skipped and 0 failed.
Brightness figures are on `cp_process_f12` (live TF2 and the viewer at the same camera, 1280 by 720, mean linear luminance of one rectangle, times 1000); the `koth_toxic` vat figures are RGB at one pixel at the same camera. Changes matched against a TF2 capture say so, and so do the ones that are not.

- **A frame with no 3D sky or water in view now carries TF2's exposure.** The viewer applied the auto-exposure only on frames that also drew a 3D-sky or water view, so a camera looking at plain indoor or ground geometry was drawn at exposure 1 where TF2 uses 0.70 (the concrete wall 1.53 times, and the whole frame 1.66 times, TF2's brightness). Measured against live TF2 at one far indoor camera: the concrete wall reads 180.4 against TF2's 180.7 (before 276.5), the floor 150.5 against 158.1 (before 228.4), and the whole frame 140.3 against 128.3 (before 212.8). Frames that already drew a 3D sky are unchanged: at the outdoor camera the brick wall reads 440.1 before and after against TF2's 439.3 (docs/RISKS.md, the entry on the world pass getting the exposure; docs/findings/76-the-golden-comparison.md).
  This changes every shot and capture where the camera sees no sky or water, and the auto-exposure the viewer settles to on such frames may move a little, since it is now computed from a frame drawn at the right scale.
  **Not done:** one patch in that frame, white pipes behind a glass-like grating, reads 149.7 against TF2's 228.0 at the same exposure; that is a separate lighting difference the old brightness error had been hiding (docs/RISKS.md, the entry on cp_process_f12's pipes and glass panel).
- **A lamp behind a wall no longer lights a model or takes one of its four light slots.** TF2 casts a ray from the lit point to each light and drops the light when more than 8 units of the way are blocked, for every light kind including spotlights. The viewer did not, so three white spotlights behind `koth_toxic`'s wall lit its vat. The vat's right rim top now reads 16 76 50 against TF2's 14 74 47 (before 62 96 73), matched against a TF2 capture. On `cp_process_f12` the observatory domes now hold no lamp where each held four up-aimed ones behind the roofs; that was not compared against TF2 on screen (docs/RISKS.md, the entry on a lamp behind a wall; docs/findings/66-tf2-barely-uses-dynamic-lights.md).
  This applies to static props, players and other models, and a prop's styled lights; live dynamic lights are not traced, as in TF2.
  **This costs load time:** the lighting built at map load took 3.3 s without the check and 5.6 s with it on `koth_toxic`, about 2.2 s more, as measured in the viewer (a Debug build; docs/measurements/2026-11-02-b666-light-trace-load.md). The pose's lighting column on `cp_process_f12` went from 0.44 to 0.71 ms in single runs while the frame rate itself was too noisy to show it.
  **Partly offset:** the displacement part of the ray cast now sweeps in about a third of the time (over 267,527 rays on `koth_toxic`, 525 to 583 ms down to 156 to 198 ms), by testing each run of eight triangles' box first, a cut in the spirit of TF2's own displacement collision. The profiling probe's cost of the check fell from 0.89 s to 0.64 s as a result, and the output is identical (a checksum over all 13 fields of 267,527 rays is unchanged). **The viewer's load was not re-measured after that change**, so the 2.2 s above is the figure before it; the probe's gain is about 0.3 s, within the noise of the machine it ran on (docs/measurements/2026-11-02-b667-trace-cost.md).
  **Not done:** ropes, the eye light and impact-particle colors use a path that is not traced; whether TF2 traces it is inferred, not read (docs/RISKS.md, the entry on the light computation entry point).
- **A map change that switches HDR on or off resets the water's reflection and refraction targets to black,** as TF2 does when it rebuilds its render targets; a map change that keeps the HDR state keeps them. This matters only after a map with HDR lighting and one without are loaded in the same session. TF2's camera-monitor target is also rebuilt on such a change and the viewer's is not (docs/RISKS.md, the entry on water that samples a target no view wrote).

## Changes in 0.1.0-beta.58

Gate for this release (every test executed, 0 failed): core 2737, cli 75, logging 37, fonts 5, animation 5390, scene 3477, audio 383, presentation 1334, content 1896, corpus 242, rendering 1470, viewer 163; the UI suite at 84 counted as 76 passed, 8 skipped and 0 failed.
Water figures are on `ctf_2fort` (TF2 and the viewer at the same camera, the mean of a 20 by 20 pixel box, RGB); the `koth_toxic` vat figures are the same kind of box; decal and fog figures are on `cp_process_f12`, `pl_upward_f12` and `ctf_crasher`; the record named under each item holds its figures. Changes matched against a TF2 capture say so, and so do the ones that are not.

- **Water draws only the face toward you.** A water surface is two faces on top of each other, and the one facing down uses the water's "beneath" material. The viewer drew it from above, so 2fort's water looked flat grey-green over TF2's brown.
  At the camera above the water the near surface now reads 42.0 31.3 11.0 against TF2's 41.1 30.6 9.8 (before 61.2 60.6 44.0); the middle of the pond reads 83.3 59.5 30.0 against TF2's 86.6 64.7 38.3 (before 111.5 90.3 60.4); the pillars' submerged parts now show through the surface as they do in TF2 (docs/RISKS.md, the entry on 2fort's water being grey-green; docs/findings/71-the-water-views.md).
  Water has its own back-face culling now, so `TF2VIEW_MODEL_CULL` no longer changes it (with the old shared setting, `TF2VIEW_MODEL_CULL=front` removed 2fort's surface from above entirely). A water material marked `$nocull` keeps both faces; TF2 ships none, so that is untested against the game.
  **Not done:** the middle of the pond is still 4 to 8 levels low in blue, where TF2's surface carries faint bluish highlights; the cause is not found. Seen from below, the picture is unchanged by eye.
- **The screen tint and warp from inside water now draws.** 2fort's `water_warp_2fort` overlay tints and warps the frame while the camera is under the surface; the viewer drew none. At the under-water camera the distant fog now reads 56.0 70.1 66.9 against TF2's 56.9 71.1 67.8 (before 79.7 84.0 66.7), and the near floor 31.2 32.1 28.7 against 33.1 35.1 31.5 (before 46.6 39.9 28.6); the pillars warp as they do in TF2. Cameras above the water are unchanged to the decimal (docs/RISKS.md, the entry on the under-water screen overlay).
  A map change now drops the previous map's overlay textures, so a later map's own overlay of the same name draws its own picture.
  **Not done:** an overlay that is not a Refract material is drawn as nothing or a fade where Valve draws a plain rectangle, and an empty `$underwateroverlay ""` is treated as no overlay where the engine looks up a material with an empty name (docs/RISKS.md, same section).
- **Water on a moving or placed brush (a "brush entity") now draws through the Water shader.** `koth_suijin`, `koth_toxic`, `pd_farmageddon` and `pl_patagonia` carry such water (a census of the 239 installed maps found these four); it drew as the missing-material chequer, magenta and green. On `koth_toxic`'s vat the water now reads 20 88 82 against TF2's 19 86 77 (before, the chequer).
  Water that samples a target no water view has written now reads opaque black, as TF2's target does when it has never been drawn into; that is what brings the vat within a few levels of TF2 (the same camera read 0 1 1 before). TF2 launched with the water views off drew a teal vat too (19 86 77; with the views on it reads 20 86 80).
  **An approximation:** brush water drawn inside a reflection or refraction view samples a snapshot of that view's target taken at its first water draw. The engine samples the target it is drawing into, which Direct3D leaves undefined, so there is no result to match; this is a choice, not parity (docs/RISKS.md, the entry on brush-entity water inside a water view).
  **Checked on screen** only on `koth_toxic`; the other three maps use the same code path and are held by synthetic tests. Whether TF2 itself draws `pd_farmageddon`'s brush water was not verified.
- **Fog colors follow TF2's sRGB decode.** The scene and water fog colors were made linear with a plain power of 2.2; TF2's graphics layer uses the exact sRGB curve. On the `cp_process_f12` frame every changed pixel went darker by 1 to 3 levels and none went lighter; on a fogged outdoor frame of `pl_upward_f12` 35,913 pixels went darker, by up to 5 levels, on the far 3D-sky mountain. That is more than the controller's color predicts (about 1.2); the leading candidate, not checked, is a doubling overlay over the fogged surface (docs/measurements/2026-11-02-fog-colour-curve-plan.md).
  The fog-colored background clears now store the bytes TF2 stores (rather than rounded, clamped values), the clear from inside a water volume is no longer scaled by the exposure, and the water's own tint colors take the engine's table (docs/measurements/2026-11-02-fog-open-items-plan.md). The `r_shader_srgb` setting is honored for the height-fog color only, and at its default of 0 the picture is the same; the rest of what `r_shader_srgb 1` changes in TF2 (how it encodes its output) is not modeled. **Not compared against a TF2 capture on screen:** these figures are the viewer before and after.
- **Scorch marks, bullet holes and other modulating materials now match TF2's arithmetic, including in fog.**
  A plain `Modulate` material drew about twice too bright because the viewer lit it and TF2 does not: a texel of 128 over a surface of 188 drew 129 and now draws about 94 (TF2's arithmetic gives 94). A modulating material now multiplies the stored colors exactly as TF2's blend does.
  On `ctf_crasher`'s scorch with fog off, the grey surround is 1.000 against TF2's 1.000 (before 0.87), and against TF2 the ring is 0.704 against 0.725 (0.690 before the exact blend) and the centre 0.577 against 0.591 (0.554 before). The surround's fully transparent pixels are no longer drawn at all.
  Modulating materials now fog toward TF2's grey: with fog on, the scorch's ring is multiplied by 1.065 (TF2 1.065) and its centre by 1.123 (TF2 1.116). This also changes `mp_energy` on `koth_nucleus` and `arena_nucleus`, which were at full strength in fog (docs/findings/18-decals.md, docs/measurements/2026-11-02-modulate-fog-plan.md).
  **Not done:** the scorch's interior is still 2 to 3% darker than TF2's and the cause is not found.
- **Decals on models are lit by the model's light.** A bullet hole on a wooden prop was drawn at full brightness; TF2 lights it with the prop's own light, so in the dark it was a pale spot. On `cp_process_f12` (tick 40,000, three cameras, only pixels that moved by more than 3 levels) every moved pixel went darker: the hole on the dark crate stack went from a mean of 72.5 to 49.2 (39 pixels), the second camera from 54.1 to 36.5 (68 pixels), and two holes on a shelf in a lit room from 139.5 to 134.9 (38 pixels). **Not compared against real TF2 on screen** (docs/RISKS.md, the entry on a static prop's studio decal).
  **This costs load time:** the light is built when the map loads, as TF2 does, an estimated 0.85 seconds longer on the f12 demo (an estimate from the number of states built and the cost of each, not a before and after run; same entry). It adds nothing while playing.
- **A spotlight whose cone misses a model no longer takes one of the model's four light slots.** Lights are now ranked by distance times the spot cone, as TF2's light cache does, so a spot aimed away from the model scores zero. On `koth_toxic`'s vat the walls were grey where TF2's are green; now the inner rim wall reads 17 61 41 against TF2's 16 60 41 (before 13 18 16), and the outer wall 13 56 39 against 15 56 38 (before 7 13 9). This applies to players, dynamic models, static props and decals.
  A spot that misses the model's lighting point but covers part of the model now lights none of it, which is what TF2 does if its ranking multiplies the cone, a step read in pieces and not as one instruction.
  **Not done:** the vat's rim top is still lighter than TF2's (32 83 60 against 13 76 52 at one camera), and its right rim top is lighter still (see *Known gaps*).
- **Animation layer order matches Valve's.** Fading sequences are blended newest first, and every layered sequence runs its local pass. No frame with two fading sequences was captured: three before/after shots at ticks where a transition was in flight differed by 0 pixels, so this is held by tests that read exact values (docs/measurements/2026-11-01-layer-order-plan.md). The local-layer part reaches only the first-person arms (all 48 such sequences in the game files are arm animations), and only while one fades out.
- **IK-lock work is a little faster.** The accumulate part of a pose rebuild is about 0.011 ms lower per rebuild (12% of that part), and the layered path allocates nothing. The total per rebuild is not distinguished from noise at this resolution, so call it a small gain (docs/measurements/2026-11-02-iklock-compose-cost.md). The output is bit-identical in the differential tests.

## Changes in 0.1.0-beta.57

Gate for this release (every test executed, 0 failed): core 2737, cli 75, logging 37, fonts 5, animation 5378, scene 3424,
audio 383, presentation 1330, content 1890, corpus 242, rendering 1340, viewer 159, UI suite 84 of 84 counted as 76 passed + 8 skipped + 0 failed; CI on the merge commit 105e5584 green with 2 annotations, both the notice that the runner label `ubuntu-latest` moves to Ubuntu 26 (no warnings, no errors; Test run 41244338821, CodeQL run 41244338780). One UI-suite test, the speed slider's end keys, failed once in a full run at commit 0979f203 and passed in the full runs since, including this release's gate (B632).
Figures are on the `cp_process_f12` recording, one machine, first person unless it says otherwise; the file beside each
figure holds it. Several changes below are parity fixes that cost frames, and are reported as costs.

- **Scorch marks and other modulating decals are no longer darkened by the exposure (B635).** Close to an explosion on
  `cp_process_f12` the floor around a scorch drew as dark, blocky, straight-edged squares: the HDR exposure was applied to
  a decal that Valve draws with no exposure, so the scorch's neutral grey surround darkened the whole 166-unit square
  whenever the exposure sat below one (docs/findings/18-decals.md, docs/measurements/2026-10-31-explosive-decals-vs-tf2.md).
  At tick 30400 the fixed build differs from the old one in 210,577 of 542,184 pixels, and the difference image is the decal squares and nothing else (docs/measurements/2026-10-31-explosive-decals-vs-tf2.md).
  **Not compared against real TF2 on screen:** a frame of TF2 at the same camera was not captured, because the roaming camera's pitch cannot be set from the console in demo playback (docs/measurements/2026-10-31-explosive-decals-vs-tf2.md).
  Only frames that draw a 3D-sky or water view carried the exposure into the world, so a far camera drew the old and the new build identically (0 pixels) and a close one very differently (docs/measurements/2026-10-31-explosive-decals-vs-tf2.md; the cause is open, B636 under *Known gaps*).
- **A Modulate material on world brushwork now multiplies instead of drawing opaque, and five shipped `$additive` Modulate
  materials multiply as Valve's shader does (B635).** A Modulate brush drew its own texel opaque (176 over a 188 surface) and now multiplies (docs/findings/18-decals.md).
  The five are `effects/red`, `effects/combine_binocoverlay`, `models/props_nucleus/mp_energy`, `models/vgui/filmscreen_dark` and `models/effects/comball_glow1`; they were drawn added and fogged to black
  (docs/findings/18-decals.md). **`mp_energy` on `arena_nucleus` and `koth_nucleus` changes look and now gets no fog (B637)** (docs/RISKS.md, B637).
  Held by synthetic render tests, not by a capture of those maps (docs/findings/18-decals.md).
  **Not done:** a plain Modulate draws about twice too bright (B638), a modulating draw takes no fog (B637), a decal is not alpha-tested (docs/measurements/2026-10-31-explosive-decals-vs-tf2.md); see *Known gaps*.
- **Gestures, reloads and transitions accumulate their own layered sequences, each with its own IK-lock bracket, as Valve's
  `AccumulatePose` does (B624, B625, B626).** A gesture's or a fading transition's layered animation was never played; now it is (docs/RISKS.md, B624; plan: docs/measurements/2026-10-31-sequence-autolayers-plan.md).
  Measured as pixels on f12, camera held: a soldier mid rocket-jump playing `ReloadStand_PRIMARY_loop` (tick 30000) changes in 19,894 of 542,184 pixels
  (before, the launcher hangs from one hand; after, both arms hold it raised), and the voice gesture `gesture_primary_help` (tick 29900) in 4,088 pixels
  (the left hand goes up to his head); a repeat of the same build differs in 0 (docs/RISKS.md, B624; the HUD band is excluded from both counts).
  **Not compared against real TF2 on screen:** this is what Valve's structure produces, and whether it matches the game is the owner's call (docs/RISKS.md, B624).
  **This costs frames:** roots total 0.488 to 0.530 ms per root rebuild, +0.042 (+9%), with 12.9 to 15.9 samples a rebuild; a parity cost, not a regression to chase (docs/measurements/2026-10-31-b624-cost.md).
  Against the start of the day's work the roots total is still about 0.08 ms lower (0.608 to 0.530) (docs/measurements/2026-10-31-b624-cost.md).
  **Not done:** the transition order (B633), local layers inside nested sequences (B634), autoplay IK rules in their own context (B631); see *Known gaps*.
- **A failed IK lock solve still pins the foot (B622).** Valve slams the captured rotation onto the foot even when the solve fails; ours skipped it (docs/RISKS.md, B622).
  No visible change was measured: the one failing solve located on f12 (tick 58301, 3 failures in 2,794 solves) came from a hitbox query for a bullet decal, never from a drawn pose, and no scene pixel moved in the two shots taken for B624 (docs/RISKS.md, B622, B624).
- **Face flex is cheaper.** `flex` per rebuild fell from 0.607 to 0.463 ms, the means of three runs against three (-0.144 ms, 24%); the ranges are 0.565-0.675 before and 0.424-0.537 after, apart (docs/measurements/2026-10-30-flex-for-cost-after.md).
  Two of the six runs (one before, one after) were taken while the machine was slower, so adjacent pairs differ by 0.028 to 0.251 and the pairs are noisier than the means; the three earlier before runs read 0.527-0.546 (docs/measurements/2026-10-30-flex-for-cost-after.md, docs/measurements/2026-10-30-flex-for-cost.md).
  The output is bit-identical in the byte test (195 frames, three models) and 0 pixels differ at a talking scout's face, with a deliberately changed build differing in 1,877 (docs/measurements/2026-10-30-flex-for-cost-after.md).
  `camera` and the frame mean are not claimed: their ranges overlap (docs/measurements/2026-10-30-flex-for-cost-after.md).
  **Not done:** about 9 ns for each vertex animation applied remains, and where it goes is not resolved (docs/measurements/2026-10-30-flex-for-cost-after.md).
- **Bone setup decodes each pair of keyframes in one pass.** Base plus layer sampling fell from 0.360 to 0.274 ms per root rebuild in the second set of three runs (docs/measurements/2026-10-31-frame-pair-one-pass.md).
  **The first set of three carried load noise** (0.360 to 0.318, roots total -0.020, inside the run spread of about 0.1 ms); the second spread only 0.012 ms across its runs, and the safe statement is sampling down by 0.06-0.09 ms per root rebuild (docs/measurements/2026-10-31-frame-pair-one-pass.md).
  The pose is kept dense through accumulate: the roots total did not move measurably (0.495 before; 0.475 and 0.492 in two sets), base plus layer sampling is about 0.01 ms lower, and `adjust` fell from 0.0043 to 0.0020 ms (docs/measurements/2026-10-31-dense-pose.md).
  The output is bit-identical in the differential tests: 711,568 + 102,516 real-model samples for the frame pair, 188,256 real grid blends and 504 real builds for the dense pose (docs/measurements/2026-10-31-frame-pair-one-pass.md, docs/measurements/2026-10-31-dense-pose.md).
- **New viewer development control `TF2VIEW_MODEL_VERTS`.** `"3"` caps the vertices each model draw submits (0 skips the draw), keeping every bind and state change, to split a pass's GPU time into vertex work and per-draw cost; it changes the picture, and a cap that is not a multiple of 3 draws partial triangles, so use 3 or 0 (`tf2demoview --help`; docs/RISKS.md, B597).
- **Measurement note: per-pass GPU figures depend on whether any part of the window is visible.** Clear, Sky3D and World GPU time are comparable only within one visibility state; the frame mean, render thread, `camera`, `advance` and `hud` do not move with it: 6.73 ms in one state against 6.69 ms in the other, ranges overlapping (docs/measurements/2026-10-30-gpu-state-selector.md).
  Run per-pass GPU measurements with the window off screen (`TF2VIEW_WINDOW_POS=-3000,100`) (docs/measurements/2026-10-30-gpu-state-selector.md).

## Changes in 0.1.0-beta.56

Gate for this release (every test executed, 0 failed): core 2737, cli 75, logging 37, fonts 5, animation 5352, scene 3401,
audio 383, presentation 1327, content 1861, corpus 242, rendering 1275, viewer 159, UI suite 84 of 84 with 0 skipped; CI on the merge commit efd5d496 green with 2 annotations, both the notice that the runner label `ubuntu-latest` moves to Ubuntu 26 (no warnings, no errors; Test run 41055706448, CodeQL run 41055706449).
Figures are on the `cp_process_f12` recording, one machine, first person unless it says otherwise; the file beside each
figure holds it.

- **The pose is built beside the frame in flight, and the main thread no longer waits for it (rung 3, D239).**
  `camera wait` in the steady first-person window fell from 0.491-0.509 ms to 0.000-0.002 ms (docs/measurements/2026-10-28-double-buffer-pose.md).
  The steady first-person frame on f12 fell by 0.49 ms, 7.2%; over the whole 20 s window by 0.62 ms (docs/measurements/2026-10-28-double-buffer-pose.md).
  The world was identical in both views (docs/measurements/2026-10-28-double-buffer-pose.md).
  On the empty view `camera wait` reads 0.000-0.003 ms in both builds, so nothing was left to remove there (docs/measurements/2026-10-28-double-buffer-pose.md).
  **Not done:** the wait still sits after the pose rather than at the hand-off, and it measures 0.00 ms on f12, so moving it
  buys nothing there (docs/measurements/2026-10-28-double-buffer-pose.md).
  One UI-suite test hung once in the merge gate; it is filed as a known flake (B609) and did not reproduce in 6 clean
  baseline suites or 6 suites of the branch (docs/measurements/2026-10-28-double-buffer-pose.md).
- **The sample walks the live entities, and the undrawable tally counts by object (B259).** The sample's closing walk
  covered all 6,456 tracks of f12 for about 492 live props; it now walks a maintained list of the tracks that answer, in
  track order (docs/measurements/2026-10-28-b259-entity-walks.md).
  Sample walk: -0.115 to -0.125 ms on `sample`; `advance` -0.141 ms on the empty view and -0.169 ms in first person,
  ranges apart (docs/measurements/2026-10-28-b259-entity-walks.md).
  The undrawable tally's string work: -0.065 to -0.070 ms on `collate` (the probe read 0.065 ms to 0.010 ms) (docs/measurements/2026-10-28-b259-entity-walks.md).
  Together 0.185 ms a frame in the empty view (6.1% of 3.02 ms) and 0.19 ms in first person (2.7% of 7.06 ms); these are
  sums of the moment-line differences (docs/measurements/2026-10-28-b259-entity-walks.md).
  **The frame time itself is not claimed:** its ranges overlap (docs/measurements/2026-10-28-b259-entity-walks.md).
  Every paused frame compared showed the same world, the queued-render verifier saw 0 changed frames, and the instance
  hashes agree between builds as closely as between runs of one build (docs/measurements/2026-10-28-b259-entity-walks.md).
  **These figures were timed on the first implementation, before the review rounds changed it** (a per-track ordinal map,
  a refusal of a track listed twice, and changes to how the tally keys its cache); the timing was not repeated afterwards,
  and the review-round code is checked by tests and the gate, not by a new timing (docs/measurements/2026-10-28-b259-entity-walks.md).
  Behaviour change: a recording whose track list names the same track twice now fails to build instead of drawing it
  twice; the gate's committed recordings never do, which was checked on those recordings only, not on every recording
  you may own (docs/RISKS.md, B259, 'Filed at the merge').
- **Less garbage per frame (B599).** Four allocation sites were removed, each its own change and each timed ABBA+BAAB in
  both views, with the world pixels matching and the queued-render verifier reporting 0 changed frames (docs/RISKS.md, B599).
  Measured as a chain of the four steps (not one paired run): first-person main-thread allocation 750,856 to 448,810 bytes
  a frame, about -40%; GC pause 0.22-0.23 ms to 0.15-0.17 ms a frame (docs/RISKS.md, B599, 'Chained, not paired' paragraph).
  Per item, first person / empty view main-thread bytes a frame: econ attribute walk -105 KB (-14%) / -11 KB (-2.8%),
  `camera pose` -0.101 ms (1.7%) and the frame -0.095 ms with ranges apart by only 0.005 ms, so marginal (docs/measurements/2026-10-29-econ-attribute-walk.md);
  impact batches -121 KB (-18.7%) / -79 KB (-20.6%), `camera particles` -0.057 ms, frame not claimed (docs/measurements/2026-10-29-impact-batches.md);
  effect entities -43 KB (-8.1%) / -41 KB (-13.5%), `camera particles` -0.025 ms, frame not claimed (docs/measurements/2026-10-29-effect-entity-callbacks.md);
  attachments -33 KB (-6.8%) / -32 KB (-12.2%), nothing claimed on time (docs/measurements/2026-10-29-attachment-matrices.md).
  The census that ranked the sites is docs/measurements/2026-10-29-allocation-census.md.
  **A frame-time gain is claimed only for the attribute walk, and only marginally;** the others are kept for the bytes
  they save (docs/measurements/2026-10-29-econ-attribute-walk.md).
  The attribute walk gives exactly the old result for all 6,750 shapes tested (15 list shapes for each of the three lists, under both item-id answers, 15 × 15 × 15 × 2; a test compares each with the old algorithm: tests/Tf2DemoSalvage.Core.Tests/Scene/EconAttributeResolutionTests.cs).
- **Exporting and compiling a demo keeps a game event's text bytes exactly (`-a`, `-c`).** Old clients sent a name change
  with a space between every byte, which is not valid UTF-8; the reader turned each stray byte into a replacement
  character, so rebuilding the demo wrote a different event (386 bits became 610, and 378 became 602 for the later rename)
  (docs/findings/02-net-messages.md).
  Over every writable message of the 24 committed demos (441,637 messages) the only mismatches were four
  `player_changename` events, two each in the 2010 (build 4231) and 2011 (build 4604) scripted recordings; after the fix
  none differ (docs/findings/02-net-messages.md).
  The event is written back as the bytes it was read from (docs/findings/02-net-messages.md).
  **Not done:** the `-a` text form still prints that one event as a declined raw record (RISKS B611), so it cannot be
  edited as text; the bytes survive (docs/findings/02-net-messages.md).

## Changes in 0.1.0-beta.55

Gate for this release (every test executed, 0 failed): core 2713, cli 75, logging 37, fonts 5, animation 5352, scene 3379,
audio 383, presentation 1323, content 1859, corpus 236, rendering 1270, viewer 159, UI suite 84 of 84 with 0 skipped; CI on
the merge commit cb7dbb21 green with 0 annotations (Test run 40663194687, CodeQL run 40663194672). Figures are on the
`cp_process_f12` recording, one machine, first person unless it says otherwise; the file beside each figure holds it.

- **New setting: `demo_retimeview`, default 1. Point-of-view demos recorded over a jittery connection get a smoother
  first-person camera (D238).** TF2 stamps each packet of a point-of-view demo with the time the recording client received it, and
  the camera positions are spread along those stamps, so a connection that delivers two packets in one tick and none in the
  next shows as uneven camera speed. The server's own tick is in every packet. With the setting on, the camera's **position**
  is spread along the server's tick; the view angles stay on the stamps, as TF2 plays them. `demo_retimeview 0` gives TF2's
  exact camera. To turn it off, put `demo_retimeview 0` in `settings.cfg`, or for one run use `tf2demoview <demo> +demo_retimeview 0`.
  On a stuttering demo a user reported (a pl_pier match, 23 players): camera-position pacing unevenness (CV of speed) 0.877 to 0.246, and
  frames more than 50% off their neighbors 20.7% to 3.2% (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  The same packet rate without any jitter reads 0.111, so what is left is partly the player's own motion (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  A calm 2013 recording: 3.3% to 1.2% of frames. A modern loaded match (`rgl-pug-2026-08-10-pov`): 30.7% to 21.3%
  (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  Where the server itself lost time, the camera holds for a frame. A teleport (a respawn) that falls across a stamp gap is held, as
  TF2's own teleport rule holds it, instead of being smeared over several frames (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  A demo whose packets carry no server tick, or whose stamps and ticks disagree by more than 8 ticks, plays as TF2 plays it.
  A SourceTV demo is unchanged by the setting: it records no view, and the one specimen checked answered nothing at all 23,899 of its ticks, on or off (docs/measurements/2026-10-27-retime-view-by-server-tick.md).
  No frame-time figure is claimed; nothing there is a time (docs/measurements/2026-10-27-retime-view-by-server-tick.md). The costs are under *Known gaps*.
- **Opening a map takes about half a second longer, and no static prop's lighting is built while the demo plays (B607).**
  The viewer now builds every static prop's lighting when the map loads, as TF2 does, instead of when each prop first comes
  into view. Before play on f12: +0.5-0.6 s (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  In a 20 s run of play: 233 colour-mesh builds (10.8-17.3 ms) to 0, and static-state builds to 0 (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  Those builds were a stall as each prop came into view, not a per-frame cost (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  **Frame time is unchanged:** 8.37-8.38 ms against 8.35-8.39 ms (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  The screenshot matches outside the frame-rate readout (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  The load-time figures predate two counter fixes, so only the total, +0.5-0.6 s, is supported (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
  **These figures were timed on the first implementation, before four review rounds changed it** (a cached ranking for
  bump-mapped props, read-only views of the cached lists, a dropped rebuild); the timing was not repeated afterwards, and f12 draws
  no bump-mapped prop that would exercise the cached ranking (docs/measurements/2026-10-27-static-prop-handle-at-load.md).
- **Static props no longer check every dynamic-light slot (parity).** The viewer read all 32 dynamic-light slots for every
  static prop every frame; TF2 reads only the lights that are live.
  Static-prop lighting (`baked`): 0.450-0.488 ms to 0.050-0.075 ms a frame, -0.40 to -0.44 ms (docs/measurements/2026-10-27-static-prop-lighting.md).
  Frame: **-0.37 to -0.47 ms, 4.4-5.5%** (docs/measurements/2026-10-27-static-prop-lighting.md).
  The screenshot matches outside the frame-rate readout (docs/measurements/2026-10-27-static-prop-lighting.md).
  **Not exercised by these runs:** f12 had no live dynamic light and no styled light at any drawn static prop in the window, so
  the dynamic-light path is checked by tests, not by this timing (docs/measurements/2026-10-27-static-prop-lighting.md).
  Empty view: no change, because no prop is visited there (docs/measurements/2026-10-27-static-prop-lighting.md).
- **The HUD's font check takes constant time (B608, parity).** Each character of HUD text used to search a list of font
  handles; TF2 checks a bound.
  On an empty view, `hud` 0.61-0.81 ms to 0.25-0.30 ms, -0.41 ms; the chat panel 0.29-0.39 ms to 0.011 ms (docs/measurements/2026-10-27-empty-view-breakdown.md).
  **The frame time is not claimed to have fallen:** the ranges overlap, and other passes read higher in the after build (docs/measurements/2026-10-27-empty-view-breakdown.md).
  Steady window 3.81 to 3.35 ms; 3.45 to 3.35 ms with one outlying run left out (docs/measurements/2026-10-27-empty-view-breakdown.md).
  First person is one run per build: `hud` fell 0.31 ms, with no spread, supporting only (docs/measurements/2026-10-27-empty-view-breakdown.md).
  The screenshots match outside the frame-time overlay, but the chat had faded in both, so they cannot speak for the chat's
  own text, and the world was not compared (docs/measurements/2026-10-27-empty-view-breakdown.md).
- **The world is walked only through the parts the visibility set reaches, as TF2 does (B259).** The listed leaves and
  surfaces are unchanged on `cp_process` and `cp_badlands` (docs/measurements/2026-10-28-pvs-node-prune.md).
  Camera setup in first person: 0.761-0.770 ms to 0.404-0.415 ms, **-0.36 ms, 5.3% of the frame** (docs/measurements/2026-10-28-pvs-node-prune.md).
  The sky view's share: 0.198 ms to 0.050-0.052 ms (docs/measurements/2026-10-28-pvs-node-prune.md).
  **Most of that saving became waiting.** The main thread now finishes sooner and waits longer for the render thread to finish
  the previous frame (`camera wait` 0.253-0.263 ms to 0.554-0.568 ms); the render thread's own time did not change (docs/measurements/2026-10-28-pvs-node-prune.md).
  Frame in the steady window: **-0.12 ms**, ranges apart, and only with one disturbed run left out (docs/measurements/2026-10-28-pvs-node-prune.md).
  Over the whole 20 s the ranges overlap and there is no difference (docs/measurements/2026-10-28-pvs-node-prune.md).
  Empty view: no change claimed (docs/measurements/2026-10-28-pvs-node-prune.md).
  The screenshots match in the world at one paused tick with two cameras; nothing on a moving path was compared (docs/measurements/2026-10-28-pvs-node-prune.md).

## Changes in 0.1.0-beta.54

Gate for this release (every test executed, 0 failed): core 2680, cli 75, logging 37, fonts 5, animation 5352, scene 3360,
audio 383, presentation 1321, content 1859, corpus 235, rendering 1252, viewer 159, UI suite 84 of 84 with 0 skipped; CI on
the merge commit green with 0 annotations. Figures are on the `cp_process_f12` recording, one machine, first person unless it says
otherwise; the file beside each figure holds it.

- **Attachment queries no longer rebuild a skeleton the same frame already built (parity).** The viewer advanced its bone
  clock once per drawing pass; TF2 advances it once a frame, so every query made after a pass saw a stale clock and rebuilt.
  Attachment builds: 7.4-7.5 to 3.5 a frame (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  The burst search that makes the queries: 0.55-0.56 to 0.32-0.33 ms a frame (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  Frame: **-0.43 to -0.53 ms, 4.7-5.8%** (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  From tick 30031 on, the bones drawn equal the old build's on every label compared; the first ~30 ticks are outside what
  that comparison can judge (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
- **Detail sprites (grass) are sorted per leaf, as TF2 sorts them.** Gummo, first person, in detail range:
  detail cost 0.729-0.753 ms to 0.454-0.459 ms a frame, **-0.27 to -0.30 ms** (docs/measurements/2026-10-27-detail-transport-b577.md).
  Frame 8.93-9.27 ms to 8.71-8.83 ms, ranges apart (docs/measurements/2026-10-27-detail-transport-b577.md).
  The sort is Valve's own heap sort, which is not stable, so sprites at exactly equal distance can swap places with
  the previous version (docs/measurements/2026-10-27-detail-transport-b577.md).
- **New setting: `cl_threaded_bone_setup`, default 0, as in TF2.** At 1 the skeletons the previous frame used are posed
  on the worker threads before the frame. With it on the pose equals the off pose on every label compared (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  `setup` falls 0.13-0.17 ms (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  **The frame time did not separate:** 8.64-8.72 ms off, 8.53-8.68 ms on (docs/measurements/2026-10-27-bone-clock-and-threaded-setup.md).
  It stays off.
- **No measured change:** the playback bar's tick label is skipped when it has not changed, and a one-shot particle effect
  that finished is served from a cache. Neither moved the frame (docs/measurements/2026-10-27-detail-transport-b577.md).
  They stay as parity and allocation tidying. The cost in particle dispatch is in the live effects' offers, not the finished
  ones, and is not yet split out (docs/measurements/2026-10-27-detail-transport-b577.md).

## Changes in 0.1.0-beta.53

Released 2026-10-27.

Gate for this release (every test executed, 0 failed): core 2680, cli 75, logging 37, fonts 5, animation 5346, scene 3346,
audio 383, presentation 1306, content 1859, corpus 235, rendering 1252, viewer 157, UI suite 84 of 84 with 0 skipped; CI on
the release commit green with 0 annotations. Figures are on the `cp_process_f12` recording, one machine, first person unless it says
otherwise; the file beside each figure holds it.

- **The sun costs almost nothing now (B594).** A sky trace used to test every piece of terrain along its whole 57,016-unit
  length, though the walls had already stopped it. It now stops where the walls stop it, with the same answers.
  Sun: 0.457-0.465 ms to 0.012-0.013 ms a frame, with the same 1.52-1.55 calls a frame (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  Frame: 9.37-9.55 ms to 8.74-8.94 ms, **-0.6 ms, -6.5%** (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  The sun is 0.45 ms of that; the rest is *estimated*, not timed, to be other traces that take the same limit (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  Empty view: frame 3.60-3.63 ms to 3.53-3.55 ms, -0.06 ms (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  On the real map, 0 of 50,000 traces differ from the old answer (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
- **Particle effects are stepped on several threads, as TF2 does (`r_threaded_particles`, default 1).** The picture is the
  same. The step splits across your physical cores minus one, and effects with 4 steps or fewer stay on one thread.
  Particle step (`bursts/step`): 0.275-0.282 ms to 0.196-0.204 ms a frame, -0.07 to -0.09 ms (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  **The whole-frame gain is not established:** frame 8.93-9.03 ms to 8.74-8.94 ms, and the two ranges touch (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  To go back to one thread, put `r_threaded_particles 0` in `settings.cfg`, or use `+r_threaded_particles 0` for one run
  (`tf2demoview --help`). Thresholds of 0 and 16 gave the same step as 4, so 4 is kept without a measured advantage (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
- **A face uploads only the part of its stream that can move (B597).** Each model sends its first-to-last animated
  slots instead of the whole stream. The picture is the same (tests compare every pixel).
  Upload: 3.155-3.159 MB to 1.261-1.265 MB a frame (docs/measurements/2026-10-26-b597-flex-range.md).
  Flex span: 0.296-0.305 ms to 0.149-0.156 ms a frame (docs/measurements/2026-10-26-b597-flex-range.md).
  **Frame time did not separate:** 10.04-10.17 ms before, 9.99-10.31 ms after (docs/measurements/2026-10-26-b597-flex-range.md).
  A cache that skipped a face whose animation had not changed was tried and removed: under 1% of faces held still (docs/measurements/2026-10-26-b597-face-cache.md).
- **Occlusion tests are uploaded once a frame.** Occlusion pass: 0.372-0.377 ms to 0.174-0.192 ms, -0.18 to -0.20 ms (docs/measurements/2026-10-26-b597-constant-ring-and-occlusion.md).
  That file attributes no frame-time change to it. A second change tried beside it, constant rings, measured slightly
  slower and was removed (D235).
- **Less garbage per frame.** Three allocation sites removed. Gummo first person: 1.15-1.19 MB to 0.84-0.90 MB a frame,
  -0.30 MB, -26%; GC pause 0.20-0.23 ms to 0.15-0.18 ms a frame (docs/measurements/2026-10-25-b599-three-allocation-sites.md).
  Frame time did not separate (docs/measurements/2026-10-25-b599-three-allocation-sites.md).
- **Weapon scripts and face-sound lengths are read before play, not during it.** Main-thread file reads in play: 36 to 0
  in each of five runs; loading takes 51.5-65.9 ms for the face lengths (docs/measurements/2026-10-25-b595-part6-main-thread-reads-in-play.md).
  The mean frame time did not move beyond run-to-run spread, and the weapon scripts' load cost was **not measured** (docs/measurements/2026-10-25-b595-part6-main-thread-reads-in-play.md).
- **Player animation variants are picked the way TF2 picks them.** Where a class model has several sequences for one
  activity, the viewer now chooses at random by their weights when the player enters the activity and holds that choice
  until the activity changes, instead of always showing the heaviest. Gestures (flinches, reloads, voice commands) pick
  their variant once when they start, the same way. Picks are reproducible: seeking to a moment shows the variant that
  playing through to it showed, with three exceptions — a player who had been in that activity for more than 2048 ticks
  (31 seconds on a 66-tick server), a change too brief for playback at your frame rate to see, and a point-of-view
  demo's recorder, whose movement is read differently while seeking.
- **The cost.** About 140 KB of memory, no per-frame allocation while playing (docs/measurements/2026-10-25-d233-activity-tuples-cost.md).
- **A seek** spends about 9 ms (up to 57 ms) recovering 10 players' variants on the f12 demo, an estimated 22 ms for 24 (docs/measurements/2026-10-25-d233-activity-tuples-cost.md).
- **Four more things now follow the game, each held by tests and none seen on screen yet** (finding 97):
  - A **zoomed recorder and his gear are no longer drawn** in any view, including a monitor (B598). A decal can still
    land on him. A player you follow stays visible in a monitor. **Not checked:** a point-of-view demo where the
    recorder scopes, seen in third person.
  - **Detail props (grass) reach out to the plain `cl_detaildist`,** and the zoom's field-of-view factor now reaches the
    detail fade (B580). Not re-run on f12.
  - **A camera monitor lights the followed player through the light cache,** as the game does (B594). No screenshot taken.
  - **A sequence of zero or negative weight** is treated as the engine treats it when choosing (B584).
- **A running point-of-view recorder is no longer predicted to stand still so often (B604).** Collision with walls and
  slopes now uses Source's published clip, so a player resting against a wall is not stopped dead by it.
  Gaps where prediction says still while the server says over 100 u/s: 7,723 to 2,369 on etf2l-12025 (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  The same on `rgl-pug-2026-08-10-pov`, a match whose map matches: 3,194 to 1,000 of 94,321 gaps (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  The footstep ground probe also treats a player clip as ground (tests only). The remainder is open (see *Known gaps*).
- **Rewinding a point-of-view demo re-reads far less.** On etf2l-12025, mean 6.978 ms to 0.026 ms (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  Commands re-read a rewind: 57,714.9 to 40.9 (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  This holds only for a file the viewer can show has a simple shape (D234). Any other file is re-read from its start, up to 44.778 ms on that demo (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  Of 75 demos swept, all 75 were simple; the other 708 of 783 had not been swept when this was written (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  The 0.026 ms run did not check that the desktop was quiet (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).

## Changes in 0.1.0-beta.52

Released 2026-10-25.

- **The HUD's texture sheets are now loaded when the HUD starts, as in TF2,** not at the first kill drawn with each one.
  Before, the main thread read each sheet from disk in the middle of play. In one cold-disk run that read cost 361.1 ms and 223.9 ms inside two stalls (`docs/measurements/2026-10-25-b595-sync-io-in-hud-and-pose.md`).
  Warm disk, `cp_process_f12`: main-thread file reads in play went from 45 to 33 over 20 s, none of them a HUD sheet (`docs/measurements/2026-10-25-b595-sync-io-in-hud-and-pose.md`).
  **Not shown yet:** a cold-disk run after the change. The reads moved out of play; a stall disappearing was not observed, so treat the cold-disk benefit as expected, not measured.
- **The first-person view builds its draw list faster.** A set of props was compared member by member; it now compares by reference. What is drawn does not change.
  `cp_process_f12`, first person, `drawlist` per frame: 0.56 and 0.46 ms before, 0.22 and 0.21 ms after (`docs/measurements/2026-10-24-drawlist-parts.md`).
  The filter part: 0.30-0.35 ms before, 0.06 ms after (`docs/measurements/2026-10-24-drawlist-parts.md`). This was in beta.51 and was left out of its notes.

## Changes in 0.1.0-beta.51

Released 2026-10-25.

- **The viewer's log file is now written in the background (D230).** Writing it used to pause playback for up to about a
  tenth of a second now and then (`docs/measurements/2026-10-24-d230-async-file-log.md`). A log on disk lags by a fraction of a second while the viewer runs, and it is complete
  after a normal close or a crash the viewer can report. Ending a frozen viewer with Task Manager still leaves its log current up to the freeze
  (see *Known gaps*).
  Main-thread time spent writing the log, per 60 s run on `cp_process_f12`: 5.6-691.1 ms before, 0.0 ms after (`docs/measurements/2026-10-24-d230-async-file-log.md`).
  **This removes the log's share of the hitches, not all of them.** Frames over 100 ms across five 60 s runs: 7 before, 4 after, all four in one run, as `hud` and `pose` stalls that show no log time (`docs/measurements/2026-10-24-d230-async-file-log.md`).
  Their cause is not yet explained; one candidate, `hud` texture reads, is addressed in beta.52 but not shown to be the cause.
- **Two repeated log lines are quieter.** The viewmodel skin line is written once per skin change, and the muzzle-flash
  line is written only at Debug level. Each used to be flushed to disk from the frame (`docs/measurements/2026-10-24-b595-first-use-builds.md`,
  `docs/measurements/2026-10-24-muzzle-flash-log-line.md`). What is drawn does not change.

## Changes in 0.1.0-beta.50

Released 2026-10-24.

- **Detail props (grass and small sprites) cost almost nothing to place.** Like TF2, the viewer now reaches only the
  detail props in the leaves near the camera instead of every prop in the map. The drawn detail is unchanged.
  On `cp_process_f12`, first person: detail step 0.55 ms to 0.002 ms a frame (measurements/2026-10-23-b580-detail-reach.md).
  Whole frame about 13.1 ms to about 12.3 ms (measurements/2026-10-23-b580-detail-reach.md).
- **The HUD event feed no longer walks the whole match every frame.** What the HUD shows is unchanged.
  Empty view: its stage 0.13-0.20 ms to 0-0.02 ms a frame (measurements/2026-10-23-hud-event-feed-window.md).
- **The viewer now draws on a second thread by default**, as TF2 does. `mat_queue_mode` defaults to TF2's own `-1`:
  on a machine with two or more physical CPU cores each frame is drawn on a second thread, and on one core it is drawn
  on the main thread as before. On the author's `cp_process_f12` recording this was measured at about 14% faster.
  Frame time: 13.04 ms to 11.25 ms (finding 98, measurements/2026-10-23-queued-render-thread-rung-2.md).
  To get the old behaviour back, set `mat_queue_mode 0` in `settings.cfg`, or use `+mat_queue_mode 0` for one run.
  A `settings.cfg` saved by an earlier version keeps following the default, because the viewer writes defaults as
  comments.

## Changes in 0.1.0-beta.49

Released 2026-10-23.

- **New setting: `mat_queue_mode`.** Set it to 2 to draw each frame on a second thread, as TF2 does with its own setting
  of that name. It is off by default, so the viewer behaves as before. It was measured on the author's `cp_process_f12`
  recording, in first person at 1280x720, over repeated alternating runs on a quiet machine.
  Frame time: 13.04 ms to 11.25 ms, 76.7 to 88.9 fps, about 14% faster (finding 98, measurements/2026-10-23-queued-render-thread-rung-2.md).
  TF2 turns this on by itself when the machine has two or more physical CPU cores; the viewer does not yet, and a later
  release may make it the default after more testing.
- **Screenshots, `--shot` and seeking wait for the second thread** to finish its frame before they read anything.
- **Mirrors and monitors show their own camera's view.** On maps such as Boardwalk they used to draw the main view's
  geometry, so the room behind the player showed as black (finding 98).
- **Alt+Enter no longer starts DXGI's own full screen switch**, which could hang the viewer in the threaded mode. Full
  screen still works through the viewer's own control.
- **Developer note.** `--measure` prints two new parts, `camera wait` and `queue render thread`.

## Changes in 0.1.0-beta.48

Released 2026-10-22.

- **A sound no longer freezes a frame the first time it plays.** A sound that was not loaded yet used to be read from
  the game files and decoded in the middle of a frame. It now loads in the background and starts as soon as it is
  ready, which is how TF2 treats a sound whose data has not arrived. On the author's `cp_process_f12` recording, over
  60 seconds of playback, sounds read or decoded on the render thread went from 5 to 0 (finding 90).
  The one hitch the game's own log flagged, a 171 ms stall on a voice line, is gone (finding 90). The trade: such a
  sound starts 1 to 28 simulation ticks late the first time it is heard (finding 90), and a stop that arrives while it
  is still loading now cancels it. A stop for a sound that was never loaded no longer loads it.
- **Less memory churn per frame.** Seven more per-frame allocations are gone (corpse physics, corpse animation
  copies, layer lists, placement matrices, the healing beam and the HUD's vertex array). On the same recording the
  render thread went from 1.21-1.26 MB to 0.94-1.01 MB allocated per frame (finding 91), and all threads together
  from 2.50-2.98 MB to 1.54-1.83 MB per frame (finding 91), with fewer garbage-collection passes in 60 seconds
  (1,631-1,903 to 945-1,124, finding 91). Frame times did not change measurably, so this release makes no frame-rate
  claim for it.
- **Developer notes.** Findings 90 and 91 and risks B568, B570 and B574 in the repository's `docs` folder record how
  these were measured.

## Changes in 0.1.0-beta.47

Released 2026-10-21.

- **The viewer draws faster.** In first person on the author's `cp_process_f12` recording, a frame went from about
  16.5-17.1 ms to about 14.5-15.3 ms, and with nothing in view from about 7.3 ms to about 5.6 ms. The largest single
  part was a one-millisecond wait after every frame that served only accessibility and test tools. It now runs only
  when such a tool is attached to the window.
- **Less memory churn per frame.** Memory allocated per frame fell from about 7.7 MB to about 5.1 MB over all threads
  (the render thread from about 4.0 MB to 2.2 MB), because skeleton poses and inverse-kinematics lists are reused.
  This also shortens the collector's pauses.
- **Fewer playback hitches from sounds.** Weapon draw and reload sounds are loaded while the demo loads instead of
  the first time they play. On that recording, misses during play fell from 12 a minute to 4.
- **A saved screenshot appears only when the whole image is on disk**, so a tool or a file watcher can no longer pick
  up a half-written PNG.
- **A particle effect whose owner is out of view for a while and then returns is no longer lost.** Before, it stayed
  gone until you scrubbed.
- **Developer options.** `--measure` also prints the memory allocated per frame by the render thread, and lists
  stalls beside whether the whole process paused.

## Changes in 0.1.0-beta.46

Released 2026-10-21.

- **Large demos open faster.** Building the timeline for a 58 MB match (the `cp_process_f12` recording) went from about
  170 seconds to about 100 seconds on the author's machine, with the same memory use.
- **Fewer hitches during playback.** Surface sounds (footsteps, impacts, scrapes) are decoded while the demo loads
  instead of the first time they play. Rocket-jump smoke effects that had already finished are no longer rebuilt all at
  once after the camera moves.
- **Particle effects follow the game's rules for what is drawn and what sleeps.** An effect that is out of view is not
  drawn and goes to sleep after a few seconds, as in TF2, and one frame of particle simulation is limited to 0.1
  seconds, as in the game. On the author's f12 test the picture is unchanged: the comparison images differ only by the
  frame-rate counter and nine pixels that are off by two shades out of 255.
- **Developer option.** `--measure` prints new lines for JIT compilation and for particle work per frame.

## Changes in 0.1.0-beta.45

Released 2026-10-20. Betas 0.1.0-beta.16 to 0.1.0-beta.44 were never published, so this is the first public build since beta.15. The
sections below cover every change since, one per version.

- **`--shot` writes a companion file beside the picture.** `--shot out.png` also writes `out.png.json`: the demo's
  file name and its sha256, the map, the tick, the camera, the view size, the settings that differ from their
  defaults, the build and the command line (file names only). You can rebuild a capture from it later (D226).
  Deleting a screenshot from the viewer's tidy-up deletes its companion too. The F12 key writes one only in a
  Debug build.
- **`--like <shot.png.json>` reproduces a TF2 capture.** Give it the companion file of a TF2-side capture and the
  viewer takes its tick, camera, view size and console variables, and its demo too, from the file's folder, when
  you name none. A `--tick` or `+cvar` you pass still wins; the camera and view-size environment variables do not.
  If the demo you open is not the one the file names (different sha256), the viewer warns and still shoots. A
  file with a bad camera, or one whose demo is a path rather than a file name, is refused with the reason.
- **Static props are no longer walked every frame.** A map's static props (1,353 on `cp_process_f12`) are filed
  once and only the ones in view are posed; the picture is identical pixel for pixel in the two golden pairs
  taken (finding 83, item 1). Measured on one machine, on f12 at tick 30000 in a Debug viewer, looking at nothing
  (`TF2VIEW_CAMERA="1613 -2821 154 89 0"`): the simulate phase fell from 1.2-1.4 ms to 0.5-0.7 ms a frame and
  the draw-list phase from 0.4-0.6 ms to 0.1-0.2 ms. The whole frame ranged 7.7-9.0 ms before and 6.0-9.4 ms
  after, with other work on the machine, so quote the phases, not the frame. A static prop you look at is still
  animated when it has an animation, which the game does not do (B560).
- **A demo whose map is missing still opens**, and the status bar says why (D224). The viewer fetches a map it
  lacks, so you should rarely see this. TF2 itself refuses such a demo. **Unverified:** that the message reaches
  the status bar on every path (see *Known gaps*).

- **`TF2VIEW_VIEWPORT_SIZE`** (`"1280x720"`, WIDTHxHEIGHT) sizes the 3D view itself; the window grows around it,
  so the view is that size at any display scaling. A value that does not parse is logged and ignored. For scripted
  captures; `--help` lists it.
- **Demo voice plays.** Voice chat recorded in a demo is heard through five voice channels, as TF2 plays it; a sixth
  speaker at once is dropped, as in the game. `voice_scale` and `voice_enable` are read. Not yet ported: the
  lowering of other sounds while someone speaks and the speaking indicator (B549, see *Known gaps*).
  Not checked by ear in a played demo.
- **`snd_musicvolume` lowers music**, as TF2 does: the sounds with a `#` in their name and no distance falloff,
  including map soundscapes, and a change reaches music already playing (B545).
- **Animated props draw their real pose.** A door or a resupply locker that animates is now posed by its bones
  instead of from one stored copy per animation step. Before, the last step of a one-shot animation blended toward
  the closed pose, so on f12 a door at tick 6520 drew shut where TF2 draws it open (finding 80). The change is
  not measurable in frame time: eight 20-second runs on f12 at tick 30000 averaged 40.1 ms (before) and 40.3 ms
  (after). A few props still differ slightly; see *Known gaps*.
- **A building or prop shows its state at the moment you are watching**, not the demo's last one. Its model, item,
  class, team, parent, owner and attachments are read for the current tick. On f12 a sentry (entity 457) drew its
  end-of-demo level 3 at tick 66600, where it was level 1 (B548).
- **Parts that move with a door are placed and lit where the door puts them.** Every child of a `func_door` on
  badwater, upward and vigil was lit from its own offset, and a grandchild was drawn only one level deep (B551).
- **Effects end where TF2 ends them.** An effect whose owner went dormant now stops emitting and fades, and one
  nothing is drawing sleeps, as TF2's particle code does, where they used to hang in the air and pile up. On f12,
  60 seconds from tick 30000, live effects stayed between 8 and 41 where they had climbed from 65 to 199
  (merge `3315abde`; finding 79). A seek replays the effects as playing does (D221).
- **Particles step once per frame on that frame's own points and time**, as TF2 does (D221, B539).
- **Smoother playback on a busy scene.** A dead player's physics was rebuilt every frame: 48.7 ms a rebuild, about 1 ms
  now. Below that, TF2's HUD texture sizes are read once, and a first-person arm nobody can see is not posed.
- **Less memory on a map.** Measured on f12, a Debug viewer, `--measure 20` (finding 80); run-to-run spread is
  about 400 MB, and the figures are one change each, not a sum:
  - A map's screen overlays decode their animated normal map once, not once per frame: the load's transient peak
    fell from 2,245 to 940 MB, the viewer's peak working set from 9.3 to 7.6 GB and peak private bytes from 11.1 to
    9.5 GB.
  - The allocation fixes behind finding 80's "after the four fixes" re-census (particle lookups, face flex
    arrays, decals, sound conversion; the finding lists each) took the large allocations of 20 seconds of playback from 1,867-2,241 MB to 67-87 MB; private bytes at the end of
    playback went from 10,689 to 8,494-8,733 MB and the working set from 8,170 to 6,015-6,249 MB.
  - Sounds are held as 16-bit, and the sound cache is capped at 512 MB, least recently used out first (the cap is
    our figure; TF2's is not in the SDK). WAV memory 387 to 194 MB; private bytes at the end 8,493-8,514 to
    8,298-8,305 MB.
  - Animated props from bones (above): private bytes at the end 7,378 and 7,370 MB before, 6,045 and 6,087 after.
  - A map load reads each texture file once, particle definitions are one compact copy per TF2 install
    (managed heap after a load, 1,026.0 to 934.2 MB), and a block texture's upload no longer copies its mip levels.
  - **The load's peak did not move**: the upload still peaks at 9.3-11.1 GB private bytes in those runs.
    The six-versus-six figures under *Requirements* have not been re-measured.
- **A map's own particle file is read** (`maps/<name>_particles.txt`, or `particles.txt` in the map), so a community
  map's custom effects appear, as in TF2 (B554, finding 81). **A particle declared twice keeps the later
  definition**, which TF2 does and the viewer did not, so 30 stock effects now come from a different file than
  before: `ExplosionCore_MidAir` and four `Explosions_MA_*` (now `bigboom.pcf`), the eleven `_unusual_parent_*`
  (now `weapon_unusual_energyorb.pcf`), `blood_decap`, `taunt_gasblast_steam`, `mini_firework*`, the three
  `speech_medic*` and others (B555). Not compared on screen in a demo.
- **The stock HUD is closer to TF2's** (finding 78; it applies when you do not pass `--hud`): the ammo and
  class backgrounds take their shape, soft edge and outline from the game's masks instead of flat blocks; the
  class background follows your team (it was red for a BLU player); the class model stands in its activity pose;
  HUD colors are gamma-corrected, which TF2's tan text needs; the ammo number paints over its shadow (B552); and
  a medic gets the ÜberCharge meter. The class portrait is drawn at tone-map scale 1, which accounts for its being
  about 20 luma darker than TF2's. The ammo golden is live (B552); the class and ÜberCharge goldens stay
  Explicit (B559): whether the portrait now matches TF2's is for those goldens to show.
- **The program has its own icon**, a film reel with a play hub in brown and gold, replacing the Windows default.
- **Developer options.** `--measure` also prints the GC's own memory and the large allocations by type.
  `--windows` (in `--help`) walks the demo into 2-second checkpoints and logs, per seek, what a window cost and
  whether it matched; nothing drawn changes (D217).

## Changes in 0.1.0-beta.44

- **Volume control.** View > Volume sets the sound volume in tenths, and `volume` works as in TF2: in a config,
  as `+volume 0.5` at launch, and in binds such as `bind m "toggle volume 0 1"` or `incrementvar volume 0 1 0.1`.
  The menu remembers its choice. **The viewer now goes silent while another window has focus**, as TF2 does by
  default; untick View > Volume > Mute when not focused, or set `snd_mute_losefocus 0`, to keep the sound
  (D218). `snd_musicvolume` and `voice_scale` are accepted but change nothing yet (B545).
- **A key that sets a console variable now takes effect immediately.** Binds like `bind x "cl_showpos 1"`, and alias
  toggles that set a variable, used to change nothing on screen. They now apply live, as a launch option does.
- **`toggle`, `incrementvar` and `multvar` work in binds**, the same way TF2 runs them: `bind x "toggle cl_showpos"`
  turns the position readout on and off, and `bind y "incrementvar cl_showpos 0 2 1"` cycles it.
- **The Settings menu and your key binds now agree.** A bind starts from whatever the menu last set, so turning the
  position readout on in the menu and then pressing a `toggle cl_showpos` key turns it off on the first press, and a
  value a key sets shows as checked in the menu.
- **A console variable reads back the way TF2 stores it.** The value is kept as you typed it. The exception is a
  variable with limits that your value went past: it then reads back as the limit. Three variables have limits:
  `viewmodel_fov` (0.1 to 179.9), `cl_interp` (0 to 0.5) and `mat_vsync` (0 to 1). This matters to `toggle` with a
  list of values, which moves on from the value the variable actually holds. A variable the viewer does not
  implement is also remembered once, not twice (B543).
- **Keyboard binds from your config now work.** Before, only mouse buttons and the free camera's movement keys reached
  your binds, so a keyboard key bound to `toggle`, a ConVar or an alias (such as a scoreboard toggle) did nothing, or ran
  the viewer's own shortcut for that key instead. Every key now goes to its bind, as in TF2; where your config binds a
  key the viewer also uses, your bind wins. Escape always leaves full screen (B547).
- **The viewer sleeps when another application is active, and the menu no longer writes launch options.**
  Along with the muting above, the viewer now sleeps when it is not the active window (`engine_no_focus_sleep`),
  as TF2 does, and wakes when you return. Choices made in the menus are remembered as settings only; they are
  never saved as launch options (D218).
- **A long match needs much less memory for its timeline.** The timeline now shares what does not change from
  one moment to the next. On the f12 demo it fell from 2,948 MB to 1,235 MB, with the picture and every answer
  unchanged (D217).
- **TF2's spectator panel on SourceTV and spectator-view demos.** With `cl_use_tournament_specgui 1` in your
  config you get the tournament player cards (name, health, respawn time, charge, portrait, team border);
  otherwise you get TF2's stock bars, as the game does (B516).
- **`mat_hdr_level 1` draws as TF2 does:** low dynamic range with bloom, no longer the same as level 0 (B537).
- **The sun's glow is drawn.** Sprites and particles also take the right brightness scale under the tone map,
  so tinted sprites are no longer too pale (B378).
- **A medic's heal beam, seen from the medic's own eyes, starts at the weapon's muzzle** instead of at the
  camera (B539).

## Changes in 0.1.0-beta.43

- **A paused demo no longer plays footsteps or other animation-event sounds.** Before, a demo that opened paused
  sounded the opening tick's footsteps (or not, depending on when the window changed during the load), and a seek
  made while paused sounded the steps at the new tick. TF2 fires no animation event on a paused frame, and now the
  viewer does not either. On the first frame after you press play, each player may sound one catch-up step. That
  is what TF2 does (B541).
- **`--spectate` with a name nobody has warns once.** The log line "is not playing at tick ... following the
  default" was written on every check, over a hundred times before a capture's first seek. It is now written once
  for each absence (B540).
- **Keys work again after a menu item is picked by a screen reader.** Picking a menu item through UI Automation
  left the window in menu mode: Home and End on the speed slider did nothing, and SPACE opened the title bar menu
  instead of switching the camera, until you clicked somewhere. The viewer now leaves that state by itself (B542).

## Changes in 0.1.0-beta.42

This release closes the gaps found by laying the viewer's picture beside TF2's for one moment of one demo (chase
and in-eye views of a demoman), and by reading more of your config the way the game reads it. Players, heal beams,
glows and the chase camera change the most.

- **Soldier and medic jumps play again, and medics walk in the air.** A line in each class's script that the game
  treats as a comment had been read as a setting, so every soldier and medic jump drew the standing reference
  pose and medics never took the air-walk pose (B523).
- **Canteens draw their empty skin**, not the team's skin, outside Mann vs. Machine (B523).
- **Medigun heal beams are brighter and the right colour.** The glow on the patient was too pale and too thin.
  A beam you land on by seeking now follows where its two ends were, a beam that has just been released keeps
  moving as the game's does, and a beam ends on the patient where he is drawn (B523, B527, B538).
- **Overhealed players show team-coloured pluses**, and a running patient sheds a trail of them (B538).
- **Tinted sprite particles are more saturated everywhere.** The game converts a particle's tint from gamma and
  the viewer had not, so every tinted sprite particle, not only the heal beam, was drawn too pale. This was seen
  on screen on the heal beam only (B538).
- **Particle cards honour their material's size and fade limits**, so a card very near the camera shrinks and
  fades out as in the game (B529).
- **A paused frame keeps heal beams and pluses behind a moving patient**, as the game does, where it had put
  them on him (B538).
- **Chase camera.** It pulls in at walls and eases back out when paused or after a seek instead of snapping to
  full distance, and it stops at another player standing behind the target (B528, B533).
  `spec_autodirector 0` in your config gives the fixed-direction chase the game shows on SourceTV demos, which
  looks along the map and does not turn with its target (B535).
- **Glows follow the game's depth rule.** The covered share of a glow is measured over the game's depth range,
  and `r_dopixelvisibility 0` in your config gives line-of-sight glows, as in the game (B378).
- **More of your config is honoured:** `mat_hdr_level`, `spec_autodirector`, `tf_use_min_viewmodels`,
  `mat_specular`, `mat_fullbright` and `r_dopixelvisibility`. With `mat_hdr_level` 0 or 1 the map is drawn from
  its low-dynamic-range lighting with no tone mapping, as the game does (a change takes a map reload). While a
  demo plays the game uses `viewmodel_fov_demo`, not `viewmodel_fov`, and so does the viewer. The demo's own
  `sv_restrict_aspect_ratio_fov` is read for the widescreen field of view (B537, B525, B535, B378, B518).
- **Viewmodels bob while the demo plays**, and `tf_use_min_viewmodels` draws the minimized viewmodels (B525).
- **Reflections.** Cosmetics take `$envmapfresnel`, and a shiny model's reflection loses the contrast and
  saturation shaping the game does not apply to it (B521).
- **Blended terrain with a second normal map is lit through both**, and blended terrain under water uses the plain
  blend, as the game does (B514).
- **Material and script text is read the way the game reads it.** Seven materials regain settings that an empty
  value had cut off (a gold Tomislav, two zombie skins and others), and 83 settings take their PC value instead
  of the Xbox one. A `.cfg` is read as the game reads it, so `bind k ""` and alias bodies come out right
  (B524, B532).
- **The floating health icon and target id follow the player where he is drawn**, and medigun sounds start from
  the drawn position, where both had led him by the interpolation delay (B526, B531).
- **Auto-exposure adapts at the game's rate during playback.** It had been starved of its measurement, so the
  scene's brightness lagged. A `--shot` no longer waits long for it (B520).
- **Headless runs fail loudly.** A path split by spaces, or `--spectate` with a name nobody has, exits with a
  non-zero code and a message instead of capturing the wrong thing (B522). A dead player named by `--spectate`
  is shown from behind, as SourceTV shows one.
- **The lighting-only debug view (`mat_fullbright 2`) matches the game's brightness.** It had been about 2.3 times
  too bright (B539).
- The `--help` text for `--spectate` now says a dead player is shown from behind and that a name nobody has
  exits 1 with `--shot` or `--measure` (B522).

## Changes in 0.1.0-beta.41

This release is about making the picture match TF2's. Brightness, glow and light now follow the game's own rules
in many places, so most scenes look different from beta.40 (usually brighter or closer to the game's).

- **Widescreen field of view matches TF2.** On a wide window the world's field of view is widened by the aspect
  ratio as the game does it, instead of staying at the 4:3 value (B518).
- **Left-handed viewmodels flip.** A weapon the game draws mirrored, or a spectated player who has
  `m_bFlipViewModels` set, is mirrored in first person. Your own `cl_flipviewmodels` setting is read for the
  recorder (B515).
- **Bloom.** The glow around bright areas such as the sun and the sky is drawn, driven by the map's tone-map
  settings, as in the game (B514).
- **Auto-exposure.** The scene's brightness adapts to what you are looking at and settles over a moment, as in
  the game, instead of staying at one fixed exposure. The sky takes the same brightness scale as the world, and a
  screenshot of a still waits for the exposure to settle before it is taken (B514, B519, B520).
- **Lightmaps keep the game's full range.** Very bright map light (overbright) is kept instead of being
  clipped, so lit areas that were flat now show their gradation (B514).
- **Surfaces with bump maps are brighter, as in the game.** Their baked light is normalized the way the game
  does it, which lifts bump-lit walls and floors (B514).
- **Blended terrain edges follow the blend texture.** Where two ground materials meet, the edge follows the
  material's blend-modulate texture rather than a straight fade (B514).
- **Props with bump or shiny materials are lit like TF2.** They take the map's light at their position instead
  of baked vertex colours, and props under the open sky pick up the sun (B514).
- **Tinted model materials are darker, and unlit ones take no light.** A model's colour tint now acts in the
  right colour space, which darkens tinted and painted models, and cards the game draws unlit (such as
  3D skybox trees) no longer pick up baked shading (B514).
- **Player and model skin shading is always half-Lambert**, as the game's skin shader draws it, so the shadowed
  side of a player or weapon is softer (B514).
- **Reflections on models are weaker where the game masks them.** A shiny model's reflection is masked by its
  texture the way the game masks it, and a plain model's reflection tint acts in the right colour space. Pipes,
  lamp fixtures, weapons and players lose a reflection that was too strong (B521).
- **Glows fade by how much of them is covered.** A lamp halo or sprite glow partly hidden by a wall or a model
  is dimmed by the covered share and fades in and out, as in the game, instead of switching on and off (B378).
- **Glowing sprites, beams, halos and trails match TF2's brightness.** They are now added the way the game adds
  them, which is brighter over dark surfaces. Lamp spotlight shafts also take the right brightness and fade out
  along their length, where they had been near-solid white cones (B521).
- **Map lighting shifts by up to one lightmap texel on every brush face.** Shadow edges and light now sit where
  TF2 puts them, instead of being squeezed toward one corner of each face. This changes the look of nearly
  every map slightly (B521).
- **The viewer reads more of your config.** `cl_flipviewmodels`, `mat_disable_bloom`,
  `mat_force_tonemap_scale` and `cl_drawhud` now take effect, read the way the game reads them (B515, B514).
- The `--help` text for `TF2VIEW_WINDOW_POS` and `TF2VIEW_WINDOW_SIZE` now shows the formats the viewer reads
  (`85,78` and `1576x889`) (B517).

Releases 0.1.0-beta.28 to 0.1.0-beta.40 were trimmed from this file to stay under GitHub's release-body limit: see the history of this file in the repository.

## Changes in 0.1.0-beta.27

- **Soundscapes switched by map triggers now play.** A `trigger_soundscape` volume linked to an
  `env_soundscape_triggerable` changes the ambience when you enter or leave it, as in the game (71 such
  soundscapes on the installed maps) (B483).
- **First person on the recording player plays the soundscape the demo recorded,** exactly, tick by tick. The
  free camera, other players and SourceTV views still work the soundscape out from the camera position (B483).
- **A soundscape with no `radius` key now has radius 0 and never wins,** as in the game's own code. Ambience that
  used to play on some maps because of that missing key may now be silent (B483).

## Changes in 0.1.0-beta.26

- **Sounds a map ships in its own file now play.** Ambience, water and the like that live only inside the map
  (pl_venice has 35) were silent; the viewer now looks in the map first and then in your install, as the game
  does (B485).
- **A map's own sound script overrides the stock entries.** `maps/<map>_level_sounds.txt` is read for the map
  being played, and an MvM map reads its four MvM scripts; where two scripts name the same sound, the later one
  wins, as in the game (B485).
- **Workshop maps find their sound script:** the map name is cleaned the way the game cleans it, so a workshop
  map's `_level_sounds.txt` is no longer missed (B485).

## Changes in 0.1.0-beta.25

- **The crosshair hides when TF2 hides it:** during an active minigame, under the match summary, while the
  player is frozen, and during the countdown before a competitive or casual round. The Ambassador's crosshair
  now scales as in TF2: 0.75 at rest, 2.5 times after a shot, shrinking back over half a second. Approximations
  are listed under *Known gaps* (B500).
- **Footsteps now play in 2007-2009 demos.** They were silent for every player in those demos, because the game
  changed its player flag bits between builds and the viewer read the later layout. The viewer now takes the
  bits from each demo's own schema. The same fix corrects the first-person water-jump prediction in old demos
  (B501).

## Changes in 0.1.0-beta.24

- **A file that is not a demo now fails fast, with the reason.** The header is checked first, as TF2 does, and
  the message reads `<file> has invalid demo header ID.` A Git LFS pointer (a demo cloned without `git lfs
  pull`) gets a hint to run `git lfs pull`. The viewer window shows the reason in its status bar and stays
  usable; `--shot` and `--measure` exit with code 1 and the reason on standard error instead of hanging; the
  command-line tool prints one line, `error: <path>: <reason>`, and exits 1, with no stack trace. A demo that
  is merely cut short still opens, as before (B499).

## Changes in 0.1.0-beta.23

- **`+cl_game_folder <path>` on the command line** sets the TF2 `tf` folder for that run only, without saving
  it. Order of precedence: `TF2_FOLDER`, then `+cl_game_folder`, then `settings.cfg`, then Steam detection (B498).
- **Menu shortcut labels follow your config after the startup folder pick:** picking the TF2 folder at startup
  reloads your TF2 config, and the menu now shows its keys rather than the defaults (B498).

## Changes in 0.1.0-beta.22

- **Pick your TF2 folder from the viewer; no environment variables.** When the viewer cannot find TF2 through
  Steam, it opens a folder picker at startup for your `tf` folder (the folder above it also works). **File > TF2
  folder...** changes it later; a demo already open keeps its game files until the next start. The choice is saved
  as `cl_game_folder` in `%LOCALAPPDATA%\Tf2DemoSalvage\settings.cfg`, in TF2's own config syntax. Cancelling the
  picker saves `cl_game_folder_ask 0`, so you are not asked again on every launch. `TF2_FOLDER` still overrides
  everything, for scripts.
- **Screenshot folder:** `cl_screenshot_folder` in `settings.cfg` sets where screenshots go. The
  `TF2VIEW_CAPTURE_FOLDER` environment variable, which nothing read, is gone from `--help`.

## Changes in 0.1.0-beta.21

- **Particles behave as in TF2:** effects start with their initial particles, long frames are simulated in the
  game's smaller steps, a burst that hits its particle limit keeps the rest for later, and random values are drawn
  in the game's order. HUD particle and model panels each get their own randomness.

## Changes in 0.1.0-beta.20

- **Demos from late 2011 to early 2013 decode:** protocols 18, 19, 21 and 22, the era of the ESEA Season 10 to 12
  LANs and Insomnia 46, now decode correctly. Their sounds and decals were misread before.

## Changes in 0.1.0-beta.19

- **Map ambience on community and event maps:** a map that ships its own ambience script (71 of the installed maps,
  koth_lazarus and pl_venice among them) now plays it. Proxied ambience follows its master as in TF2, and sound
  levels outside the game's range fall back to normal as the game does.

## Changes in 0.1.0-beta.18

- **Beams, ropes and sprite trails now draw:** spotlight shafts and other beams, the ropes and cables hung in maps
  (sagging and swaying as in TF2), and projectile sprite trails as the ribbon the game draws rather than a single
  sprite.
- **`--measure` works with the frame-rate meter off:** the frame-rate log no longer goes silent when `cl_showfps`
  is 0.

## Changes in 0.1.0-beta.17

- **No more footsteps while paused:** a paused demo, or moving the camera while paused, kept replaying the players'
  last footsteps every frame. Each footstep now plays once, when the animation reaches it, as in TF2.

## Changes in 0.1.0-beta.16

- **Map ambience, as TF2 plays it:** ambient loops play at their own pitch (Halloween maps are pitched down), sounds
  placed in the map fade with distance, each placed sound plays at the spot the map gives it, and a sound shared by
  two areas carries on as you cross between them instead of playing twice. Loops with no volume set stay silent, as
  in the game.
- **Particles:** every effect draws its own random values, so two rockets or two explosions no longer look
  identical; a rocket's smoke puffs spread along its path between ticks instead of stacking on the rocket.
- **HUD:** the round timer shows up to ten time bonuses at once, and its labels appear as soon as the timer is
  picked up in setup and overtime. The ammo count hides for Halloween ghosts, in minigames and under the match
  summary.

## Changes in 0.1.0-beta.15

- **What gets drawn, the engine's way:** models are kept in the map leaves they touch and gathered per visible leaf,
  so only what TF2 would draw is posed and drawn. Models in the 3D skybox now draw in the sky.
- **See-through models** keep the translucency their model declares, as TF2 does; a skin change no longer turns a
  model see-through.

## Changes in 0.1.0-beta.14

- **HDR, as TF2 picks it:** maps with HDR lighting draw TF2's integer-HDR path; maps without it draw their LDR sky.
- **Skies:** HDR sky textures, half-float skies and `$color` tints draw as in TF2, and the Halloween sky faces load.
- **Water reflections** keep reflected light the way TF2's integer-HDR reflection view does.

## Changes in 0.1.0-beta.13

- **Overlay fading:** only overlays whose material reads vertex alpha fade out with distance, as in TF2; the rest
  stay solid and disappear at their maximum distance (848 overlays across the stock maps).
- **Scenes:** every compiled scene is read exactly as TF2's loader reads it, including the two engineer
  jackhammer-rodeo scenes the game itself misreads.

## Changes in 0.1.0-beta.12

- **Sprites:** every sprite render mode draws the way the game draws it — glows ignore depth, normal mode is opaque,
  additive-fractional-frame sprites draw twice, and the alpha-as-grey mode uses the texture's alpha.
- **Flinches:** a flinch a model places at its first sequence is skipped as in TF2, rather than replaced by the
  chest flinch.

## Changes in 0.1.0-beta.11

- **Water:** water now reflects and refracts the world as TF2 draws it — reflection and refraction views with the
  game's fog, cheap-water distance fade, waterline view and animated normal maps.
- **Keyboard after the File menu:** opening a file dialog from a File menu expanded by a screen reader no longer
  leaves every key going to the menu bar.
- **Movement:** the recorder's re-simulated movement only steps up over ledges when the game allows it, as TF2 does.

## Changes in 0.1.0-beta.10

- **See-through surfaces:** glass, grates and other translucent world surfaces draw in the game's order, leaf by
  leaf as the world is walked, and surfaces facing away from the camera are no longer drawn.
- **Water sort order:** surfaces above, below and across the water line draw in the game's group order, for the
  world, its overlays and its see-through surfaces.

## Changes in 0.1.0-beta.9

- **Stances:** aiming, deployed and air-dash crouch poses are drawn as the game picks them — a scoped sniper, a
  spun-up heavy, a scout crouching after a double jump — and a round's losers crouch-idle as in TF2.
- **Voice and custom gestures** now play their animations instead of being skipped.
- **A model missing an animation** shows the pose the game shows for it, rather than a substitute this viewer chose.

## Changes in 0.1.0-beta.8

- **Animations follow the weapon and item:** crouching, reloads and attacks use the activity the game picks for the
  class, the weapon's role and the item's own animation replacements, and a gesture takes the player's posture at the
  moment the game plays it.
- **Point-of-view demos:** the recorder's predicted speed now drives everything that reads it, including the spy's
  cloak fade.

## Changes in 0.1.0-beta.7

- **Point-of-view demos:** your own recordings now read the string tables the demo stores when recording starts, as
  the game does. The 3D skybox fog, step height and viewmodel visibility come through, and models, sounds and
  cosmetics loaded before you hit record are no longer missing.
- **Overlay order:** overlays are drawn in the order the game draws them each frame, from what is in view, including
  on displacements and translucent surfaces, so overlapping overlays stack the way they do in TF2.
- **Safer file lookup:** a loose file outside the game folder can no longer be reached through a folder whose name
  starts like the game's.

## Changes in 0.1.0-beta.6

- **Decals and overlays:** overlays fade out at the distance the map sets for them, and decals sit on surfaces with
  the game's own depth offset, so they no longer flicker or show through.
- **Player animation:** each class plays its own activity for a weapon, as the game's activity table maps it, and
  gestures replace the base animation where the game replaces it. Class jump behavior is part of the decode, so
  crouch and landing poses follow the class.

## Changes in 0.1.0-beta.5

- **Fog:** maps now draw their fog, using the fog controller the game picks for the recording player, with radial
  fog where the server enables it and the 3D skybox's own fog.
- **Model lighting:** a model lit by more than four lights keeps the rest as ambient light, as the game does, instead
  of dropping them; lights are ranked by brightness the way the engine ranks them.

## Changes in 0.1.0-beta.4

- **Landings:** players play the landing animation after a jump, as the game does — demoman, heavy, pyro, engineer,
  sniper and spy after any jump, and every class after a rocket or sticky jump. A player crouching through the end of
  a rocket jump is drawn standing, as TF2 draws him.

## Changes in 0.1.0-beta.3

- **Overlay layers:** overlays draw in the layers the mapper gave them, one layer at a time, as the game does, so a
  marking placed on top stays on top (136 stock maps layer their overlays, e.g. cp_badlands, cp_dustbowl, cp_granary).

## Changes in 0.1.0-beta.2

- **POV demos:** the recorder's own body now moves the way the game predicts it. His recorded inputs are
  re-simulated between packets, covering items, surfaces, doors, buildings, water, taunts, karts, stuns,
  parachutes and grappling hooks. His legs turn smoothly every frame instead of stepping each tick.
- **Steam on any drive:** the viewer finds TF2 wherever Steam records it, not only under Program Files.
  `TF2_FOLDER` overrides every lookup.
- **File > Export assembly / Compile assembly**, the same text and byte-identical rebuild as the CLI.
- **Very large demos** decompile in under 100 MB of memory.
- `demo_*` settings in your config take effect without reopening the demo.

Tf2DemoSalvage is a public beta. Tf2DemoSalvage reads Team Fortress 2 `.dem` files from any period of TF2's
history, including demos the current game client can no longer play, because it decodes each demo
against the entity schema the demo carries rather than one hardcoded for a single era.

This is a **beta**: decoding is well tested; the viewer is usable and still visibly different from
the game in places listed under *Known gaps*.

## What is in the zip

| folder | program | what it does |
|---|---|---|
| `cli/` | `tf2demosalvage.exe` | Decompiles a demo to text and compiles the text back to a demo. |
| `viewer/` | `tf2demoview.exe` | Plays a demo back in 3D with the game's own maps, models, materials and sounds. |

### The command-line tool

```
tf2demosalvage <demo> -t [-e] -o out.txt     readable trace, message by message (-e expands entity snapshots)
tf2demosalvage <demo> -s                     summary
tf2demosalvage <demo> -j -o out.jsonl        JSON Lines
tf2demosalvage <demo> -a -o out.asm          assembly text, which compiles back:
tf2demosalvage out.asm -c -o rebuilt.dem
tf2demosalvage --help                        every option
```

The decoded form goes to standard output and stays pipeable; diagnostics go to standard error. Memory
does not grow with the demo's size: 44 to 51 MB for demos of 9 MB, 1.3 GB and 2 GB (measured 2026-10-01).

### The viewer

Open a demo from the window, or pass it on the command line. `tf2demoview --help` lists every flag and
environment variable. Your own TF2 config (`.cfg`, or a mastercomfig-style `.vpk`) works as-is for
key bindings; commands the viewer does not implement are ignored rather than rejected. The viewer's own
settings (TF2 folder, screenshot folder, chosen HUD) live in `%LOCALAPPDATA%\Tf2DemoSalvage\settings.cfg`;
environment variables are for scripts and debugging only.

The File menu also has **Export assembly** (the open demo as text) and **Compile assembly** (text back
to a byte-identical demo), the same as the command-line tool's `-a` and `-c`.

## Reporting problems

The viewer writes one log per run to `%LOCALAPPDATA%\Tf2DemoSalvage` (`viewer-<date>-<time>-<id>.log`,
newest 50 kept). Send the newest one with the demo's name and what you did. The command-line tool
writes no log file; send its console output.

## What has been verified

Each claim below is a measurement, not an expectation.

- **Merge gate (beta.81):** 30,611 tests executed on `7c17ed4ae` and 1 failed, which reads the window's source for fields nobody sets and did not see two set as a pair; they are set one by one since, and that assembly (252) passed on `8981fb7a5`, the release's own code. The UI suite on `7c17ed4ae` passed 104 of 108. Two of the four had another program's window in the way and passed when they were run again. The other two, which take this page's pictures, were right: with the new list the viewer's window could not be put on top of others. That is mended, and the 19 UI tests of the window's own parts passed on `8981fb7a5`. Two checks against TF2's own pictures, the sun on Lakeside and the ÜberCharge meter, are switched off and did not run. What was set beside TF2, and what follows its source alone, is said at each change above.

- **Merge gate (beta.80):** the release's own code (`96580f288`) read 30,398 tests executed and 0 failed, all twelve assemblies above their floors, and the UI suite 106 of 107. The last pressed "end" before the jump back it was checking had landed; the test now waits for the landing, and passed when it was run again. Two checks against TF2's own pictures, the sun on Lakeside and the ÜberCharge meter, are switched off and did not run. What was set beside TF2, and what follows its source alone, is said at each change above.

- **Merge gate (beta.79):** the release's own code (`c4bda8b44`) read 30,263 tests executed and 0 failed, all twelve assemblies above their floors, and the UI suite 106 of 107; the last, whose menu had closed before its entry was found, passed when it was run again. Two checks against TF2's own pictures, the sun on Lakeside and the ÜberCharge meter, are switched off and did not run. What was set beside TF2, and what follows its source alone, is said at each change above.

- **Merge gate (beta.78):** the release's own code (`352086349`) read 29,649 tests executed and 0 failed, all twelve assemblies above their floors, and the UI suite 107 passed, 0 failed. Two checks against TF2's own pictures, the sun on Lakeside and the ÜberCharge meter, are switched off and did not run. What was set beside TF2, and what follows its source alone, is said at each change above.

- **Merge gate (beta.77):** the release's own code (`e0ca1ebd7`) read 29,399 tests executed and 0 failed, all twelve assemblies above their floors. The UI suite's 107 tests each passed on that code, in three runs: the first passed 72 and lost 35 because a game held the screen's front, where those tests refuse to type; 21 of the 35 then passed on GitHub's machine, and the other 14 here once the front was free. One check against TF2's own picture, the sun on Lakeside, is switched off and did not run. What was set beside TF2, and what follows its source alone, is said at each change above. Whether TF2 plays a mended demo was not tried: the ones at hand are older than today's TF2 plays.

- **Merge gate (beta.76):** the release's own code (`4fc4ae326`) read 27,805 tests executed and 0 failed, all twelve assemblies above their floors, and the UI suite 107 passed, 0 failed; two checks against TF2's own pictures, the sun on Lakeside and the ÜberCharge meter, are switched off and did not run. What was set beside TF2, and what follows its source alone, is said at each change above.

- **Merge gate (beta.75):** the release's own code (`eb5b5ae64`) read 26,777 tests executed and 0 failed, all twelve assemblies above their floors, and the UI suite 103 passed, 2 failed. One of the two held that the picture with HDR off is darker everywhere than TF2's with HDR on, which B514's fix made untrue; TF2's own picture with HDR off is what the viewer is now held to there, within 1 step of 255 in twelve parts of the frame, a check that had been switched off as failing since October. The other lost one press of the space key just after full screen was left; it passed three times when run again in the same company, and why it was lost is not known (B1082). A medigun's beam was not compared with TF2 after B1072 changed the order in which effects are set up; a flame, a rocket, an explosion and a damaged sentry's smoke were.

- **Merge gate (beta.74):** the release's own code (`d772e9147`) read 25,884 tests executed and 0 failed, all twelve assemblies above their floors, and the UI suite 99 passed, 0 failed. Its first run found that a document named a test by a name it no longer had, which was fixed, and lost three UI tests to somebody using the desktop before it was stopped; the whole of both was run again. The movie file was read back with `ffmpeg` and Windows' own readers, picture for picture and sample for sample.

- **Merge gate (beta.73):** each code merge since beta.72 (B894, the clip export, B1019) ran phase 1 with 0 failed, then the UI suite. The release's own code (`5ce34346d`) read 25,165 tests executed and 0 failed, all twelve assemblies above their floors, and the UI suite 99 passed, 0 failed, 4 skipped. Its first gate run failed one test, which had found that the chosen sound mix was lost at a demo's second schema block; that was fixed and the whole gate run again. The clip export was run in the real viewer, by the command line and by `startmovie`: 9 seconds of a demo gave 540 pictures and 9.000 seconds of sound.

- **Merge gate (beta.72):** each code merge since beta.71 ran phase 1, all twelve assemblies at or above their floors with 0 failed, then the UI suite. The last merge (`5971b921d`: B1012, B1013, B1015, B1016 and the frame cost work) read 24,904 tests executed and 0 failed, and the UI suite 98 passed, 0 failed, 4 skipped. Its first UI run failed one test while the owner was using the desktop; the run after it is the one counted. Merges whose first UI run failed were traced to the owner using the desktop, another window holding the foreground, or a worktree without the local demos, and passed when run again alone (D262); B931 and B932 merged with one UI test failing, which came from the jump stalls B932 and B934 then fixed. The playback, the seek and the sound changes were read from tests, offscreen renders and logs. The comparisons with TF2 that were made are listed at the top of *Changes in 0.1.0-beta.72*; nothing else in this release was compared with a TF2 frame on screen, and no sound was listened to.

- **Merge gate (beta.71):** each merge in this release (B814, B811 with B816 on one stacked gate, B820, B822, B803 and B808, B821, B825, B823, B824, B831) ran phase 1 with every assembly at or above its floor and 0 failed, then the UI suite. The last merge (B831, gated at 996fbade4) had every assembly above its floor (presentation 2029); its first UI run, which the owner says they disturbed, failed one test (D262), and the rerun gave 85 passed, 9 skipped, 0 failed. The B824 merge (gated at 56cc77051) read presentation 2027; the B823 merge's gate read core 3293, scene 5421 and presentation 2011. The UI suite gave 85 passed, 9 skipped, 0 failed of 94 at the B803 and B808 merge and after, and 84 passed, 9 skipped, 0 failed of 93 before it (B814, B811, B816, B820, B822). The B821 merge's first UI run failed 61 tests after one viewer launch overflowed its stack in the item model panel's layout, a file that merge does not touch, and every later setup then failed; its rerun passed, and it has not recurred in the four gates since (B825, B823, B824, B831). Its cause is not known; under the project's rule a local UI failure that clears on the next run is not filed (D262). Each fix's test was red before its fix or under a recorded sabotage, as each entry's review sections in `docs/RISKS.md` record. The bind table, the menu's shortcut keys and the wireframe outlines were read from tests and offscreen renders, not looked at on a shown window. No lost device was provoked for B814, and no viewer run used the author's own configs for B820.
  Nothing in this release was compared with a TF2 frame on screen.

- **Merge gate (beta.70):** the last merge (B779, gated on 21bc50d27, main fae363344) passed all twelve assemblies with 0 failed: core 3171, cli 75, logging 37, fonts 6, animation 5455, scene 5344, audio 672, presentation 1760, content 2178, corpus 273, rendering 1743, viewer 187; the UI suite at 84 passed, 9 skipped, 0 failed of 93. The main before it (930b8f33b) passed the same way. The merges through B790 each reported every assembly at or above its floor with 0 failed; the last two (B785 and B786, B796 and B797) ran phase 1 on the combined main after their phase 2, and the B796 and B797 merge's UI rerun gave 84 passed, 9 skipped and 0 failed of 93 after a first run read LFS pointers in its worktree. The wireframe merge (B788 and B791) also gave 84 passed, 9 skipped, 0 failed of 93.
  Nothing in this release was compared with a TF2 frame on screen.

- **Merge gate (beta.58):** all twelve assemblies passed (core 2737, cli 75, logging 37, fonts 5, animation 5390, scene 3477, audio 383, presentation 1334, content 1896, corpus 242, rendering 1470, viewer 163), with the UI suite at 84 of 84 counted as 76 passed, 8 skipped and 0 failed (both phases ran on the release commit's code, 946e6cae). During this release's earlier gate on the water work, one UI test (a cursor-drift check) failed once by a single pixel on a shared desktop and passed alone and on a full rerun (docs/RISKS.md, the entry on the speed slider).
  The water, fog, decal and lighting changes are held by tests that read exact values and by the before/after boxes in *Changes in 0.1.0-beta.58*; the water and under-water changes were also compared against a TF2 capture of `ctf_2fort` at the same cameras, and the `koth_toxic` vat against one of its own. The decal-light and layer-order changes are not compared against real TF2 on screen.

- **Merge gate (beta.57):** all twelve assemblies passed (core 2737, cli 75, logging 37, fonts 5, animation 5378, scene 3424, audio 383, presentation 1330, content 1890, corpus 242, rendering 1340, viewer 159), with the UI suite at 84 of 84 counted as 76 passed, 8 skipped and 0 failed. CI on the merge commit 105e5584: Test and CodeQL green, annotations only the Ubuntu 26 runner notice.
  The decal, gesture and flex changes are held by tests that read exact values and by the figures in *Changes in 0.1.0-beta.57*; the gesture and decal changes are not compared against real TF2 on screen.

- **Merge gate (beta.56):** all twelve assemblies passed (core 2737, cli 75, logging 37, fonts 5, animation 5352, scene 3401, audio 383, presentation 1327, content 1861, corpus 242, rendering 1275, viewer 159), with the UI suite at 84 of 84 passed and 0 skipped. CI on the merge commit efd5d496 green with 2 annotations, both the notice that the runner label `ubuntu-latest` moves to Ubuntu 26 (no warnings, no errors; Test run 41055706448, CodeQL run 41055706449).

- **Output unchanged by the speed changes (beta.53):** the ranged face upload gave the same pixels as the whole stream in four frames of one model and from four sides of the laughing soldier (docs/measurements/2026-10-26-b597-flex-range.md).
  The bounded sky trace differed from the old one in 0 of 50,000 traces on the real map (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
  The mode-2 queue verifier reported 0 changed after the ranged upload, with no positive control for the verifier itself (docs/measurements/2026-10-26-b597-flex-range.md).
  The threaded particle step is held by tests that compare it with the serial step, not by pixels (docs/measurements/2026-10-26-threaded-particles-and-sun.md).
- **Not measured in beta.53:** a run on a quiet machine of the point-of-view seek costs after the B604 fix (docs/measurements/2026-10-26-pov-recorder-seek-scan.md), and the four parity changes on screen.

- **Memory and speed (beta.45):** every figure is in this section's memory and playback bullets
  with its run (f12, Debug viewer, `--measure 20`); sources are finding 80 and the merge commits named there.
  Not measured: a Release viewer's memory, p50 and p99 frame time (`--measure` prints means), and the six-versus-six
  match of *Requirements*.
- **Merge gate (beta.45):** all twelve assemblies passed (core 2661, cli 75, logging 17, fonts 5, animation 5339,
  scene 3173, audio 366, presentation 1227, content 1814, corpus 230, rendering 1178, viewer 152), with the UI suite at
  82 of 82 passed and six `[Explicit]` goldens not run (the two class-and-health portraits, the ÜberCharge meter, the
  lakeside sun, granary at level 0, and the golden-measure diagnostic). Presentation then gained 3 test cases and passed
  1230 of 1230. CI on the pushed commit was green.
- **Static props filed once (beta.45):** conformance tests cover the gather (facing away visits none, facing two
  of three visits those two, filed once over several frames, an entity as control). Golden shots before and after
  on f12 at tick 30000 (first person, and a free camera on the map's trees) are identical pixel for pixel outside
  the frame-time text (finding 83). Measured on one machine, shared at the time.
- **Capture companion file and `--like` (beta.45):** covered by tests of the written fields and of `--like`
  refusing a bad camera and a path-valued demo; the five committed TF2 goldens carry backfilled companions
  (D226). Not run against a live TF2 capture yet.
- **Merge gate (beta.43):** all twelve assemblies passed (core 2481, cli 75, logging 17, fonts 5, animation 5338,
  scene 2995, audio 295, presentation 988, content 1768, corpus 224, rendering 1128, viewer 135), and the UI suite
  passed 54 of 54. The paused-frame fix is checked by a conformance test written from the game's published source
  and by a UI test. **Not checked by ear in a played demo** (B541).
- **Picture parity (beta.42, B514 to B539):** the viewer was compared against the live game with a golden
  comparison on the f12 demo, and each fix above was made from the game's published source or its engine binary
  and covered by tests and the merge gate. Re-measured after these changes at tick 60000, as linear brightness
  over a 16 by 9 grid of tiles against the game's own screenshot from the same camera: the indoor comparison
  camera reads 96 to 102% of TF2 in every tile, and the outdoor camera reads 92 to 105% in every tile but one,
  whose difference is a control point's state. The merge gate and the UI suite (52 of 52) passed, and CI's Test
  workflow is green again. Players and weapons were compared with the game at one moment of that demo (chase and
  in-eye views of a demoman, near tick 63600), and the differences found were fixed except the heal glow cloud
  (see *Known gaps*). **Not seen on screen:** the viewmodel bob, which only moves while a demo plays, and most
  of the particle tint changes, which were seen on the heal beam only.

- **Refracting models (B506):** covered by the 0.1.0-beta.33 test suite and the merge gate. Refract trails cost no
  measurable frame rate on sanctum. No demo we hold contains a Bazaar Bargain, so this was not checked on a real
  demo; see `docs/RISKS.md` B506.
- **Early map fetch (B507):** covered by the 0.1.0-beta.32 test suite and the merge gate; see `docs/RISKS.md` B507.

- **Every protocol TF2 has shipped with that a demo could be found for: 11, 14, 15, 16, 18, 19, 21,
  22 and 24.** The test suite carries one demo per era and point of view, recorded on a client of
  that period: 2007 (build 3258, first-person and SourceTV), 2008 (build 3420, both), 2009
  (build 3862, first-person), 2011 (build 4604, both), 2013 (build 1729296, both) and a 2020 match.
  All decode and round-trip in every test run. Protocols 18, 19, 21 and 22 are verified on full
  2011-2012 ESEA and i46 recordings held in the local corpus only (builds 4735, 4743, 4833, 5126);
  committed specimens for them await short recordings on period clients. Protocols 12, 13, 17, 20
  and 23 have no known surviving demo, so they are untested.
- **Both points of view.** First-person (POV) recordings and SourceTV recordings decode alike; most
  eras above are tested with a POV and a SourceTV recording of the same session.
- **A census of 459 distinct real-world demos** (2026-09-30): the entity stage failed on none. At
  that time 214 passed every stage; every failure class it found has been fixed since (pause
  messages, demos cut off mid-command, Steam Voice audio, two 2010 SourceTV demos, the 2007 SourceTV
  schema cut, oversized files in the CLI). **The census has not been re-run since those fixes**, so
  the post-fix pass count is not yet measured.
- **Text round-trips to the identical file.** A demo decompiled to assembly and compiled back
  reproduces the original bytes, held by the test suite for every era above.
- **The TF2 folder picker and File > TF2 folder... menu item** are covered by unit tests of the folder
  precedence and validation and by the UI suite, which now runs on its own settings file and never touches
  yours (B497).
- **`+cl_game_folder` and menu shortcut relabeling** (beta.23) are covered by a command-line UI test and unit
  tests (B498).
- **Non-demo input** (beta.24): an empty file, a Git LFS pointer and an unrelated file are each refused with the
  header-ID message, and a truncated real header still opens; covered by unit tests and by the headless `--shot`
  exit code (B499).
- **Crosshair hiding and footsteps in old demos** (beta.25): the hide conditions, the frozen flag in 9-, 11- and
  32-bit flag layouts and the Ambassador scale are covered by synthetic tests with exact values; footsteps in
  the 2008 SourceTV and 2009 POV specimens went from 0 to thousands of steps, with the 2013 specimen unchanged
  as control (B500, B501).
- **Map-shipped sounds and level sound scripts** (beta.26): synthetic tests with exact values cover a map's file
  shadowing the install's, extending it, being forgotten on the next map, a later script overriding an earlier
  one, the MvM script order and workshop name cleaning; pl_venice's own wind sound is absent through the install
  and decodes once the map's file is read. Override order was settled by reading the game's sound-emitter
  binary (B485). Not yet checked by ear in a played demo.
- **Trigger soundscapes and recorded soundscape** (beta.27): synthetic tests with exact values cover trigger
  entry and exit, and the recorded parameters replacing the simulation; against a koth_lakeside POV recorded for
  this, every recorded soundscape entity matches on every tick in first person, with someone else's view as
  control. The game's missing-radius behavior was settled in its shipped engine binary (B483). Not yet checked by
  ear in a played demo.
- **Cloak and screen overlays (B508, B509):** covered by conformance and render tests and the merge gate. On the
  serveme SourceTV demo a cloaking spy rises to the 0.95 cap and reads as a red-tinted warp of the wall behind
  him; on a point-of-view demo the recorder's uber draws the red overlay at tick 95960. Compared by eye in
  `--shot` captures, not yet side by side with the game.
- **Cloak and Dagger for every spy, Your Eternal Reward corpses, Halloween stealth, animated overlays (B508,
  B509):** covered by conformance and render tests and the merge gate, each fix reverted alone and its own test
  reddened. A Cloak and Dagger spy running on an empty meter on pl_upward reads 0.5 at full speed (0.95 without
  the install's schema); the probe over eleven local matches found Cloak and Dagger on spies in eight and 39 Dead
  Ringer corpses, none cloaked. **No demo we hold has a Your Eternal Reward victim or the Halloween stealth
  spell, so those two were not checked on a real demo.** Not yet compared with the game by eye.
- **Camera monitors (B511):** covered by conformance tests and the merge gate. On the `koth_boardwalk` specimen,
  the middle stage mirror reads the soldier (R 83 G 46) with monitors on and a dark R 18 G 21 with
  `cl_drawmonitors 0`, checked by an output-level test. The extra pass cost about 0.2 ms of a 28 ms frame, inside
  that map's run-to-run noise. Not compared with the game by eye.
- **Face flex (B513):** covered by conformance tests and the merge gate, each part reverted alone and its test
  reddened. Medic 687 flex animation on `koth_product` (medic 12: 3,785 vertices differ from the no-animation
  control); scout voice-line lip sync on granary 2013 (2,548 vertices differ from the no-sentence control); soldier
  laugh taunt (7,965 to 8,105 vertices moving, furthest 1.79 units, none before the scene); spy corpse 24 wears its
  own face. Frame cost showed no difference beyond noise. Not compared with the game by eye.
- **Model tangent frame (B512):** covered by conformance tests and the merge gate, each part reverted alone and
  its own test reddened. On the serveme SourceTV demo, spy 7's lit pixels move with the frame (56 of 409) and his
  cloak refraction follows it (125 of 391). Frame cost showed no difference beyond noise. Checked by eye: the owner
  looked at a first-person capture of the f12 demo at tick 3000 on 2026-10-08 and said it looks fine.
- **Recorder landing sounds (B172):** covered by conformance tests and the merge gate. On the 2009 badlands POV
  demo, 4 landings are predicted, each within one packet of a hard landing the server's own fall speed shows, with
  the same volume; the server made 7. Not yet checked by ear in a played demo.
- **Rope impulse, shake, holiday lights, cable bump, dormant ends (B478):** covered by conformance tests and the
  merge gate; each fix was sabotaged and the right test reddened. Output level, on the 2011 viaduct SourceTV rope:
  the bump term against its own control, and bulbs drawn red on grey. Impulse (4 of 239 installed maps) is in no
  demo we hold, and the lcor sweep did not finish, so it is untested on a real demo. `ShakeRopes` is
  unreachable in TF2's server code. Not yet checked by eye against the game.
- **Refract trails** (beta.31): conformance tests cover the refract shader port, the trail batching and the frame
  copy; fog was read from the game's published shader source, with the fog colour taken unscaled (an
  interpolation). Not yet checked by eye against the game (B476).
- **Skip replay and multi-tick frame order** (beta.30): HUD and animation-event sounds in skipped ticks deal the
  wave deck as the engine's skip does; timings measured on the f12 demo (forward to tick 90,006 about +4 s,
  rewind to tick 50,000 about +0.9 s). Not yet checked by ear in a played demo (B504, B505).
- **Wave deck, frame order and skip** (beta.29): synthetic tests with exact values cover the deck, the
  within-tick order and the skip; on the f12 demo's 2,629 blasts in 876 three-wave blocks, each block is a
  permutation of its waves. Each part was reverted alone and reddened its test. Settled in the game's engine
  binary and published source (B503, B504, B505). Not yet checked by ear in a played demo.
- **Sound script values and draw order** (beta.28): synthetic tests with exact values cover the narrowed volume,
  pitch and sound level, the draw order, the per-foot footstep cache, the medigun pitch and the friction sound's
  channel and volume; a shipped script's volume is checked against the game's stored value. Each part was reverted
  alone and reddened exactly its test. Settled in the game's sound-emitter binary and published source (B487,
  B502). Not yet checked by ear in a played demo.
- **Voice from every era:** Speex (2007 to 2011), Steam Voice / SILK (2011 to 2016), CELT
  (2016 to about 2018) and Opus (since).

## Known gaps

Things a user is likely to notice. Each has an entry in `docs/RISKS.md` in the repository.

- **Weapons and effects (beta.74), open:**
  the recorder's own shots are missing for the few weapons the viewer does not predict yet, such as the Dragon's Fury, and between a switch of weapons and the server's answer to it (B947).
- **Sound, open:**
  after a jump, the map's hums take the echo of the room you land in, where playing there keeps that of the room they began in; in the recorder's own eyes this is right (B1051);
  a few parts of TF2's room echo that none of its own files use are missing, so a custom `dsp_presets.txt` that does can sound different (B1052);
  two sounds of the same moment, a shot's two layers for example, can start 12 to 150 thousandths of a second apart, since sound is prepared on its own thread; `snd_mix_async 0` avoids it (D304);
  a setting only TF2's menu has saved, such as `snd_surround_speakers 2`, does not reach the viewer; put it in your `autoexec.cfg` (B1100).
- **A new window size while paused (beta.75), open:** half a second after the size stops changing, the viewer works out what the HUD showed. Late in a full match that takes
  a few seconds, during which the picture stands and play does not start (B1060).
- **Jumps and playback (beta.72), open:**
  a first jump into a part of the demo the viewer has not read yet freezes the last frame until it has read it, as TF2's does (D292); on `z1800` that is up to 30 to 34 seconds at the start of a 57,551-tick match, and TF2's own skip is faster (docs/measurements/2026-12-22-d292-jump-ahead.md);
  how much memory a very large demo needs, such as the 1.3 GB and 2 GB specimens, has not been measured on the new player;
  a frame takes longer than in beta.71, because the viewer now steps TF2's client each frame where it used to look answers up: 8.7 to 8.9 ms against 8.3 to 8.5 in first person on one full match, 5.6 to 5.7 against 4.4 to 4.5 from the free camera on another (docs/measurements/2026-12-24-collector-budget.md);
  a few models that change with the moment are not chosen as TF2 chooses, because a demo does not hold what TF2 asks (B882);
  an old demo on a map TF2 has changed since without renaming it is drawn on the version you have installed when the recorded one cannot be found; of the 120 map versions this project's demos recorded, it holds 45 only in another version and has not searched for them yet; the status bar says so, and doors and players can then look wrong (B894, B1018);
  a map the viewer fetches is downloaded whole before the demo decodes, where the two used to run side by side (B883, a question for the owner);
  on a SourceTV demo, switching the camera or the player leaves the auto-director on, where TF2 turns it off (B855);
  the free camera starts where you last left it, where TF2's starts from the view before it (B1237).
- **The world (beta.77), open:**
  naming the players of a mended demo by a server log was tried on made-up logs only, since no real one is at hand (B1298);
  with outlines on, what Mannpower and a coach outline has none, and all go for a moment while a jump runs (B1228);
  glows, light shafts, ropes, smoke stacks and grass in water, seen from above it, take the air's fog and not the water's (B1109);
  effects TF2's client makes by itself that are still missing: the bubble over one who waits for a taunt partner, and most of Halloween's (B1310).
- **The HUD (beta.77), open:**
  what is still missing: in a player's own recording the list of his weapons as he switches; in a custom HUD the display of the keys held (B901); and, seen in few demos, those who wait to be revived and a duel (B1309, B1310, B1338).
- **Effects, hats and corpses (beta.72), open:**
  a parachute over a Halloween kart is missing (B1097);
  the HUD's item pictures show an item's ordinary paint and not its Halloween spell (B1009);
  a corpse starts up to a frame ahead of TF2's (B1227), and one on the ground comes to rest up to an inch from TF2's physics, up to six inches on one limb of a scout (B983, measured against `vphysics.dll`).
- **Wireframe and the debug views (beta.70), open:**
  the other debug views (`mat_drawflat`, `mat_luxels`, `mat_normalmaps`, `mat_bumpbasis`, `mat_leafvis`, `mat_showlowresimage`) are not yet checked against TF2's cheat gate or its drawing (B806);
  a map's own `Wireframe` material would draw the textures it names, where TF2's wireframe shader reads none (B807; TF2's own wireframe material names none, so nothing differs on screen);
  the viewer's own `CTRL+w` key turns wireframe on with `sv_cheats` at 0, which TF2's cheat gate would refuse; that exemption is filed as a question for the owner (B792).
- **Sound draws (beta.70), open:**
  four sound producers seed from one range, so two of them can draw the same stream (B794).
- **Settings and the command line (beta.70), open:**
  a live `cl_detaildist` or `cl_detailfade` stays under the map's cap and survives the next level load, where TF2's overrides the cap and reverts at the next level (B800).
- **Loading (beta.70), open:**
  after the graphics device is lost, the map is read again on the window's thread, with the window not responding (B814; the largest phase of a demo switch took 13 to 18 seconds on a large map, B146; the reload itself is not timed), and the reload ends the level's sounds and state, where TF2 restores only the device (recalled, not read); a looping sound that was playing, such as a medigun heal loop, may stay silent until its next scheduled start (not traced; B819);
  a level's models reach the graphics card on the first frame after the load rather than during it, so that frame takes the load's cost (B815).
- **Faces (beta.69), open:**
  the shared eye target is set once a frame in our draw order, where TF2 sets it at every draw of every view (B780);
  the StatTrak module's eyes and target in a player model panel are not TF2's (B778), and the freeze panel's and spectator bar's item panels keep an eye target of their own instead of the one every face shares (B804);
  a resting worn item or corpse eases its slow face shapes in over its first frames in TF2 and shows them settled at once here (B805);
  a worn item or corpse whose model has face shapes but no face controls shows its rules' resting shape, where TF2 shows none (B809), and after a map change a model the next map replaces can keep the old model's resting face values and moved vertices (B810);
  a Teeth material's mouth values are set per draw, where TF2 leaves them in the shared material (B777).

- **Shadows (beta.63), open:**
  shadows fall on the world and on brush entities, and models take none, as in TF2 (not a gap);
  one player's shadow has been compared against live TF2 by looking (f12, viewer tick 6652); the blob, corpses and the secondary views have not.
- **Water, fog and lighting (beta.59), open:**
  ropes, the eye light and impact-particle colors use a light computation that does not check line of sight to each lamp; TF2 is inferred, not read, to check it there (B668);
  one patch of white pipes behind a glass-like grating on `cp_process_f12` reads about 34% darker than TF2's at the same exposure (149.7 against 228.0, B669);
  after a map load that switches HDR on or off, the viewer's camera-monitor target keeps the previous map's last picture where TF2 rebuilds it (B662);
  the main view's fog-colored clear for a far-clipped map is not modeled, nor the clear from inside a fogless water volume (B655);
  a prop's lights are ranked together where the engine ranks its static four and then appends the draw's (B654);
  `r_shader_srgb 1` is modeled for the height-fog color only (B656);
  a static prop's decals are missing from water reflections and refractions (B642);
  two animation divergences are filed and unmeasured (B650 and B651).
- **Decals and modulating materials (beta.58), open:**
  the interior of a scorch is 2 to 3% darker than TF2's (B641, cause not found);
  a reflection or refraction view draws every translucent run, including sort groups it should leave out (B640).
- **Animation (beta.58), open:** fourteen smaller divergences found by reading Valve's bone setup against ours, each in `docs/RISKS.md`: B614 (frame blend threshold), B615 (jiggle bones step on demo time), B616 (IK on a ragdoll, unverified), B617 (bone flex drivers not implemented), B618 (duck-jump shifts every bone, believed inert), B619 (a gesture's activity is translated on every build), B620 and B621 (frame pair and remapped-animation blend indices), B623 (a scaled model drops its lock brackets), B627 (knee direction not carried to the solve), B628 and B629 (bone-mask test and slerp at zero, unverified), B630 (lock solve clamps both weights) and B631 (autoplay IK rules share one error list).
- **A viewer load of `cp_process_f12` took minutes (B613)** as of beta.66, decoding the whole demo for the timeline; that timeline is gone in beta.72 and the load of that demo has not been timed again. One capture of a 1.4 MB point-of-view demo took 23 to 24 seconds from start to exit (docs/RISKS.md, B968).
- **A UI test is intermittent (B632):** `SpeedSlider_AtEachEnd_ReachesSpeedsTheButtonsCannot` failed once in the full UI suite and in 2 of 2 runs alone, and passed in the other full runs recorded; the cause is not found and the keyboard focus was in the viewer's own window each time (docs/RISKS.md, B632).

- **`demo_retimeview` has limits (D238, B1401).** The camera's position can step by up to one tick of motion where it hands over to TF2's own placement: at the edge of a cut, and on the first frames of a playback or a seek that lands on a packet placed after its stamp.
  A recording that does not say how many of the recorder's commands the server had run is smoothed by the server's tick alone. Use `demo_retimeview 0` for TF2's exact camera.
- **A point-of-view recorder can still be predicted standing while he runs (B604).** Left after the fix: 2,369 gaps on etf2l-12025, 23.4% of them starting inside world geometry; its installed map is not the build the demo recorded, so a newer map is the likely cause (*interpolated*, the matching build was not fetched). On the matching-map demo 1,000 remain, none inside world brushes, and static props are the next suspect (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  **An expectation, not yet observed:** a recorder an enemy has walked into may hold still for about a second until the engine's stuck check runs, as the game does.
- **A seek in a point-of-view demo costs more than a play-through frame (B602), measured 2026-10-26; not measured again on the new player.** Recovering the recorder's movement took 14.05 ms mean and up to 85.85 ms of a seek, and 102.4 ms in one capped sample (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).
  The fix above makes the scan look further back, so those figures are stale and probably low (docs/measurements/2026-10-26-pov-recorder-seek-scan.md).

- **Occasional stalls of 50-190 ms remain** in play on a busy scene, with an unexplained cause (B595). On `cp_process_f12`, first person, five 60 s runs after the log writer change: 4 frames over 100 ms, all in one run (`docs/measurements/2026-10-24-d230-async-file-log.md`).
  Known so far: not JIT, not first-use builds, no longer the log; most are pose or particle time. The 8-run precache comparison was run on a loaded machine, so it does not settle them (`docs/measurements/2026-10-25-b595-part6-main-thread-reads-in-play.md`).

- **Ending the viewer with Task Manager can lose the last moment of its log**, usually about a millisecond of lines and
  at worst about 55 ms (`docs/measurements/2026-10-24-d230-async-file-log.md`). A normal close, or a crash the viewer can report, loses nothing; a crash that takes the process down without warning
  is the same as Task Manager.

- **The first twenty seconds or so of playback run slower than steady state** while the runtime optimizes the viewer's
  code. Turning that off made loading much slower and playback slower too, so it was reverted. Still open.
- **Frame rate is not yet where we want it.** On the author's f12 first-person test it is roughly 65 to 69 frames per
  second. The game itself, playing the same recording from the same player's view at the same size on the same machine, ran
  at about 190 frames per second, so the viewer is about 2.5 to 3 times slower (the author's measurement, one recording and
  one player; treat the ratio as an estimate; see `docs/measurements/2026-10-21-tf2-vs-viewer-f12.md`). This is the current
  priority.
- **A sound's first play can still stall for a few hundred milliseconds on a busy machine.** The cause of that wait
  is not yet understood; the game itself logged a blocked first sound read of about 170 ms on the same machine, so it may
  be the disk or the system and not the viewer.

- **The "no map" message is unverified** (B556, D224). When a demo's map cannot be fetched or found, the viewer
  is meant to say so in the status bar, and as of beta.66 the last status keeps the reason. No test has opened a demo
  with its map absent by each route (a failed download, a map the install lacks, the library, the command line), so on
  some route the bar may still say nothing.
- **A static prop in view animates when it has an animation**, which the game's static-prop draw never does
  (B560). This was so before beta.45.
- **The spectator HUD is nearly complete** (B546): as of beta.66 the target ID's health number and the control-point
  row are drawn; see docs/RISKS.md, B546, for what is left.
- **The heal glow beside a running patient is partly fixed** (B538, B539): the beam's arc toward the aim still
  differs from the game's, and the haze is fainter, with fewer pluses along the beam.
- **`mat_hdr_level 3` is drawn as 2** (B537).
- **Graphics options of TF2's highest-quality setups are missing** (B701 to B705), deferred by the owner until the
  viewer is faster. There is no multisampled edge smoothing (`mat_antialias`), no dynamic shadows (`r_shadows`), no
  water quality options (`r_waterforceexpensive`, `tf_water_resolution` and the rest), and no option for the richer
  bullet-impact and burning-gib effects (`cl_new_impact_effects`, `cl_burninggibs`). A number of smaller options are
  not offered either, for example `cl_detaildist` (distance of small ground clutter), the rope options, and the
  eye and face options. Texture quality and anisotropic filtering are already at their highest. The frame cost of each
  missing option is unmeasured (docs/RISKS.md B701 to B705). `cl_detaildist` is 1200, TF2's own default; the owner's capture config uses 8592
  (docs/measurements/2026-10-27-defaults-vs-max-quality.md).
- **Demo voice is mostly ported** (B549): as of beta.66 the viewer lowers other sounds while someone speaks, lists
  speakers on the HUD, draws the speaking label and reads `cl_voice_filter`. After a seek voice resumes at the next packet. The speaking label draws after the viewmodels' translucent
  parts where the game draws it before (docs/RISKS.md, B549).
- **Some HUD materials' texture transforms, addressing modes and `$vertexcolor` are not read** (B553); the half-texel
  sampling offset is.
- **Two animated props still differ from the game's pose** (finding 80): `w_breadmonster` (cause not traced) and
  a model whose first blended animation is a single frame, which still draws one pose. No such model was found on
  f12. A pakfile that ships a particle file under a stock path is also not modeled (finding 81).
- **`snd_musicvolume` lowers music** (B545). It applies to the sounds TF2 treats as music,
  which are `#` sounds with no distance falloff, including map soundscapes. A change takes effect on music that
  is already playing. As of beta.66 the viewer also turns every other sound down while someone speaks.
- **Some outdoor details still differ in brightness from the game** (B514 is open): a band of ground changes
  brightness at some moments of the f12 demo. Players and weapons were compared with the game at one moment of
  one demo (a demoman, near tick 63600), and every difference found there was fixed except the heal glow cloud
  above. Other classes, weapons and moments were not compared.
- **Many old versions of Valve's maps are not available yet.** The viewer now asks for the version a demo was recorded on
  (B894), but most sources hold only today's; when none has it, the installed map is drawn and the status bar says so.

- **Very large demos may still not open in the viewer.** A demo left recording on an idle server for
  hours (the 1.3 GB and 2 GB specimens found so far) works in the command-line tool. Beta.71's viewer
  needed too much memory for them because of its whole-demo timeline (B449, B439). That timeline is gone
  in beta.72, but these demos have not been tried on the new player, so nobody knows yet.
- **The viewer needs several gigabytes for a full match**, and a machine with 8 GB has not been tried on the new
  player. See *Requirements* (B433, B407, B449).
- **A truncated 2007 SourceTV schema is only completed for the one build known to truncate it**
  (build 3258). Another launch-era SourceTV demo with a cut schema would be refused with a message
  saying so (B24).
- **Some model refract materials still show the checkerboard** (B506): the 13 HL2 and test materials that use
  `$envmap` or `_rt_Camera`. `$nowritez` and `$bumptransform` are not applied on models. None of the 242 maps we
  hold places a model that uses them, so stock TF2 maps never show it; a community map might.
- **Camera monitor leftovers (B511):** the room in a mirror looks darker than in the game (not measured). The camera's `m_Resolution` is not read.
  `pd_circus` and `vsh_skirmish`, which also place a camera, were not checked.
- **Model lighting leftovers (B512):** `$selfillumfresnel` is not ported.
- **Cloak leftovers (B508):** A taunt that sets a spy's invisibility is not
  applied over the cloak. `vm_invis` is read uncapped for other players. A cloak tint can carry over to the next
  spy that shares the material. The cosmetics on a cloaked Your Eternal Reward corpse are not cloaked.
- **Rope leftovers (B478):** a holiday bulb's roll uses this project's own random stream, and the pool of 500
  light temp entities is the lights' alone here, where the game shares it with every other temp entity. A bulb
  draws its sprite's first frame only. A rope impulse or `ShakeRopes` fires at its packet's tick, and a skip
  forward fires every event it passes. `m_skybox3d.origin` is taken as the map's `sky_camera` origin, or zero
  without one.
- **Crosshair approximations (B500):** the match-summary and minigame hides are verified only on synthetic data,
  because no demo we hold contains either. The Ambassador scale follows the server's shot time, so a shot the
  game predicts ahead of the last packet appears slightly late, and in 2009 demos, whose data lacks the shot
  time, it stays at 0.75.
- **Trigger soundscape limits (B483):** the camera has no body, so a view can enter a trigger up to 24 units
  later than a player would; the Enable and Disable inputs are not recorded in a demo, so a trigger the map turns
  off mid-match is not followed.
- **Sound wave draws are approximated (B503):** the deck is dealt as the game does, and since beta.69 each sound's draws are made when it plays (B782), but the game's random stream
  cannot be reproduced, so each sound's random draw is the viewer's own.
- **A seek reads forward from a snapshot (B504):** a seek resumes from the newest snapshot behind its target and plays
  forward tick by tick, so its cost grows with the distance from that snapshot, and a jump past what the background walk
  has read waits for it (see *Jumps and playback*). These notes record no seek time for the new player.
- **Landing sounds are the recorder's only, as in the game (B172).** Three of the seven hard landings in the
  demo we measured are not predicted: the landing's command is read on the same tick as the packet that
  acknowledges it (the game's order within a tick is inferred, not confirmed). Also not ported: the landing view
  punch, landing on moving or descending ground, the grappling hook's safe-fall reset, `sv_footsteps 0` and
  Mann vs. Machine's volume rule.
- **Gesture and overlay layer animation events are not sounded** (B541).
- **Cosmetics are not drawn in first person** (B186).
- **Switching demos without restarting the viewer gets slower** (B148).
- **Demos recorded in late June 2011 were malformed by the game itself** and may not decode (B144).
- **The first-person camera's movement differs slightly from the game's** in velocity and feet yaw
  (B450).
- **One Steam Voice packet is rejected by the SILK decoder (B611).** A recording made while Steam was online has an
  80-byte Steam Voice packet that the decoder refuses with error -12; playback skips a rejected voice packet and counts
  it, so nothing stops, but that speaker is missing a frame. It is one packet in one recording; it is not known whether
  the packet or the decoder is at fault.

## Requirements

- **Windows 10 or 11, x64**, with a Direct3D 11 GPU.
- **16 GB of RAM.** One full match settled at 4.4 GB of working set and 6.8 GB of private bytes on a machine with 32 GB
  (docs/measurements/2026-12-24-full-match-memory.md); a short point-of-view demo peaked at 2.4 GB of working set (B968). A machine with
  8 GB has not been tried on the new player; on an older version it paged heavily or ran out of memory (B433).
- **Nothing else to install.** Both programs carry their own copy of .NET, so no runtime download is
  needed; unzip and run.
- **Your own Team Fortress 2 install**, for the viewer. Nothing from the game is included — no maps,
  models, materials or sounds — and no demos. The viewer reads them from your install (found through the Steam folder Steam records in the registry, then its library list, so Steam on another drive works; a `tf` folder you pick in the viewer, saved as `cl_game_folder`, takes over from that, `+cl_game_folder <path>` on the command line beats the saved one for a single run, and `TF2_FOLDER` beats all of them, for scripts) and, if it
  cannot find one, asks you to pick the folder, or if you cancel, plays the demo without the game's maps and models. The command-line tool needs only the demo.

## Licences

- **Tf2DemoSalvage** — MIT, `LICENSE.txt`.
- **tf2-pov-demo-fix** (the smoothing of a point-of-view camera is after it) — MIT, kindredtf, `licenses/TF2-POV-DEMO-FIX-LICENSE.txt`.
- **Speex 1.2.1** (`viewer/speex.dll`) — Xiph.Org BSD-style, `licenses/SPEEX-COPYING.txt`.
- **CELT 0.11.3** (`viewer/celt.dll`) — Xiph.Org BSD-style, `licenses/CELT-COPYING.txt`.
- **SILK SDK 1.0.9** (`viewer/silk.dll`) — Skype Limited BSD-style, `licenses/SILK-LICENSE.txt`.
  Tf2DemoSalvage did not write it and does not claim to; it is included under that licence, which
  grants no patent rights.
- **libopus 1.6.1** (`viewer/runtimes/win-x64/native/opus.dll`) — Xiph.Org BSD-style,
  `licenses/OPUS-COPYING.txt`.
- **OpenAL Soft 1.23.1** (`viewer/soft_oal.dll`, from the `Silk.NET.OpenAL.Soft.Native` package) —
  LGPL 2.0 or later, `licenses/OPENAL-SOFT-COPYING.txt`; dynamically loaded and replaceable.
- **.NET runtime** (bundled in `viewer/` and `cli/`) — MIT, Microsoft.
- Other third-party packages in `viewer/` and `cli/` (Silk.NET, NLayer,
  Microsoft.Extensions.Logging) are under their own licences, published with each package on NuGet.
