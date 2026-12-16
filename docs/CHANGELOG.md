# What's new in OrbitOverlay

This file is built into the app: after an update, the "What's new" window shows every section newer than the
version you came from. Format: "## <version> | <title>", then "- " points (an indented line continues a point).

## 1.21.0 | Smart stack and the memory guard
- New widget: Smart stack - one 2x1 card that shows what matters now, like the Apple Watch's: memory running out, a timer that
  rang, a print that failed or paused, a Unity build or upload that failed (at once); then a print under way, Unity building or
  uploading, a timer or the stopwatch running, the song playing; else the clock. A tap opens what it shows; the stick over it flips
  through them. Pick what it may show in the watch editor.
- Memory guard: when Windows' memory - the RAM and the page file together - is about to run out (then VRChat, SteamVR and Unity
  crash at once), a card and a buzz in VR say how much is left and what uses the most. The memory widget turns amber / red and
  shows what is left; its opened view lists what uses the most memory. On by default.

## 1.20.1 | Steam Frame: the trigger clicks at a light pull
- On the Steam Frame's controllers the trigger clicks half-way, as in the SteamVR dashboard, and the grip grabs at a firm squeeze -
  1.20.0 needed the trigger pulled all the way, hard.

## 1.20.0 | Steam Link eye tracking, 3D printer and Unity widgets
- Eye tracking with SteamVR's own eye tracking: a Steam Frame, or another headset streaming with Steam Link, now drives the eye
  cursor, gaze focus, the watch's glance and the dim - not only Virtual Desktop's. Turn on "Share eye tracking data to other apps on
  this PC" in SteamVR's Steam Link settings; the eye tracking line in Settings > VRChat says when it is off.
- The Steam Frame's controllers have bindings of their own: trigger (or bumper) clicks, grip grabs, the stick scrolls, B / X / Y and
  the d-pad's left, right and up right-click.
- New widget: 3D printer - a Bambu Lab printer on your network: the percent, the time left and when it will be ready, the layer, the
  nozzle's and the bed's temperatures, the filament; the printer's camera on a 2x2 card and in its opened view (a tap: the whole
  card). Cards when a print is finished, failed, cancelled or paused. Only reads the printer, never sends it a command: type its
  access code in the watch editor (it is kept protected for your Windows user).
- New widget: Unity - a VRChat build and upload in Unity: building, uploading and how far, done or failed, and today's. A card in VR
  when the build is done or fails and when the upload is done or fails. Needs the OrbitBridge folder (from OrbitOverlay's GitHub
  repository, unity/OrbitBridge) in the Unity project's Assets.

## 1.19.0 | Monitor frames, Internet and FBTcal widgets, refined motion
- Monitor frame and shadow (Look > Monitor frame / Monitor shadow, on by default): every monitor and window in VR gets a
  bezel in your style's own look - Modern's graphite with a power light, XP's silver, 7's glass, 95's raised grey, the
  Mac's platinum, the Terminal's phosphor box, Cyber's plate with its HUD tag - and a soft shadow under it. The screen's
  own light glows on the bezel. Nothing of the picture is ever covered, and the bezel meets the screen without a gap.
- New widget: Internet - your router and the internet checked once a second while it is on your watch: every stall, how
  long, whether your router went too, and whether VRChat dropping you came with one; a card when the internet goes and
  when it is back.
- New widget: FBTcal - whether FBTcal is ready and holds its pose while VRChat calibrates, a card when VRChat calibrates
  without it; with FBTcal 1.2, Capture (with a SlimeVR full reset), Test, Save or Discard right from the watch.
- SlimeVR: a Drift side (Stay Aligned's correction for each tracker and how fast it grows), a hand with the resets when
  you put your trackers on, and a charge plan that names a tracker that would not last your usual session.
- Mixtape: rate the song playing with stars, play a song next or add it to Up next from its row, drag Up next to
  reorder it.
- Gaze focus by the eyes follows your look faster (0.1 s on the next monitor) and no longer flickers at a monitor's edge.
- Motion (Look > Motion: Full): a soft ripple from where you press a card or a button, in the card's own colour; icons
  pop when a button goes on or off; the page steps back as a widget opens over it; cards rise and their bars fill as the
  watch comes into view.
- The battery widget on one row (2x1 and wider) shows its devices side by side, each as big as on a 1x1.
- Texts are cut where they read best: a world's name to its first part ("The Black Cat"), a photo's world a little
  smaller first, the friends online count whole ("+12"), a small folder's name without its count.
- The bar under the monitors is there again whatever your PC's uptime (it went missing after 1-4 or 18-73 hours), and
  outside theater mode it is just Theater and the keyboard.
- The bulb: a call it missed is tried again, and a stale connection no longer costs a minute.
- Lighter: an opened widget no longer redraws the page hidden under it, the watch makes no garbage while it rests or
  moves, the photo and Minesweeper cards cost a third of what they did, monitor frames are drawn once and kept, and the
  main loop no longer allocates while there is nothing to do.

## 1.18.0 | A photo gallery on the watch, SlimeVR, a camera button, recenter lying down
- Photo gallery: the photo widget's opened view (and On this day's) has a Gallery button - every VRChat photo you took,
  one sheet of them as in VR Gallery (or by day: "All | Days"), newest first. Drag it with the laser or scroll with the
  stick; the rail at its right jumps through the months and years. A tap opens a photo big, and the arrows then step
  through all of them.
- With VR Gallery installed, the gallery knows what it knows: each day's worlds, the people in a photo, your favourites
  (a heart; the heading's heart shows only those). Tap a photo's world to see that world's photos, its people to see
  theirs.
- The opened photo: a tap zooms in where you tap (drag to look round, tap again for the whole photo); a slideshow;
  and Send - VR Gallery sends your newest photo to its Discord webhook (asks first).
- New widget: SlimeVR - your trackers' batteries, signal and time left, and Yaw / Full / Mounting reset on the watch
  (each asks first). Opened, its Body side shows SlimeVR's body model live (each leg's twist against the pelvis in
  degrees) and resets just the part you pick (a leg, the legs, the upper body); Mounting reset guides you through
  your SlimeVR's own method. Needs the SlimeVR server running.
- SlimeVR alerts (VRChat > SlimeVR alerts): a card when a tracker runs low or drops out, and lying down, a Yaw
  reset offered on the watch (it never resets by itself).
- New widget: Camera - takes a VRChat photo; greyed while VRChat's camera is closed (VRChat lets no app open it).
- The recap's Today: every world you were in today (from 5 AM), how long, who was there and your photos, across
  restarts (VRCX's log, else VR Gallery's). Tap a world to see the photos you took there.
- The retro styles' photo viewers do it their era's way too: 95 Imaging's Zoom, XP's Start Slide Show and zoom
  buttons, Windows 7's Play slide show, the Mac's Double Size.
- Eye calibration (VRChat > Eye cursor > Calibrate...): look at five dots; the eye cursor then sits where you look.
- Delete a photo from the watch: the bin button asks first ("Delete?"), a second tap moves the photo into the Recycle
  Bin - never deleted for good, you can restore it from there.
- Lying on your side, Recenter (and Reset position, Join, opening the settings...) puts the monitors parallel to your
  eyes, and the keyboard towards your chin. Sitting, a tilted head or a look down at the watch keeps everything upright.
- The eye cursor is steadier and more accurate: it stays put while your eyes rest on something, no longer runs ahead
  when you turn your head, stays on the same spot while gaze focus enlarges the monitor, and a double click lands on one
  spot. A blink or a short pause in the eye data no longer hands the cursor back to your hand.
- Cyber: an opened photo fills the whole card.
- An opened widget stays open when you look away from the watch and back.
- The bar under the monitors (theater mode and the rest) is always there under the middle monitor.
- Smoother and lighter, especially in long sessions: the volume mixer no longer leaks memory, VRChat's log is read
  without turning every line into text, the dock's key pictures are unpacked only while the dock can be seen, textures
  of what you are not using are let go, the perf log works in the background, and the start-up work after SteamVR
  connects is spread over frames and done ahead where it can be - the watch's first draw before SteamVR connects, its
  other pages while it is down (from the second start on, the code is compiled ahead on spare cores too: the first
  frame took half as long).

## 1.17.0 | Virtual monitors, monitors in front of you, undo in the editor
- Virtual monitors (Desktops, at the right of the monitor map): screens that exist only in VR, to put windows on. "Add"
  installs the free Virtual Display Driver once (Windows asks you about its publisher); then "- 1 +" sets how many,
  up to 4. "Only while in VR" (on): they come with SteamVR and go when it closes, and Windows moves their windows back
  to your real screens.
- Your monitors come in front of you each time you show them (the watch's button, both grips twice, the settings, the
  tray), as SteamVR's dashboard does: Desktops > "Recenter when shown".
- How far: Desktops > Distance (0.5 - 3 m) - Reset position, Recenter and "Join into one curved screen" put the
  monitors that far away; a curved row is bent round you again at that distance. In VR a click moves them at once.
- The watch's pages turn with the stick too: point at the watch and push the stick left or right.
- The watch editor has Undo and Redo (in the desktop window Ctrl+Z / Ctrl+Y too): every change to the layout, 50 steps.
- Your Tapo bulb is found again when its address changes (a new router, the network renumbered): OrbitOverlay asks the
  network with TP-Link's own discovery and goes on at the new address.
- Focus mode works again after a layout switch (it could stay off until switched off and on).
- Smoother: the log is written in the background - while the disk was busy it held the overlay up, a few times for
  seconds.
- The light and RGB cards of one row: their buttons no longer sit on the brightness bar on a face of several pages.
- OSC: "Orbit/HeadsetBattery" (0 - 1, -1 when the headset reports none) for avatars that show it.

## 1.16.0 | Mixtape on the watch, your bulb without Lumos, eye cursor
- Now playing opens into Mixtape's whole player while Mixtape plays (or is paused with nothing else playing): the queue,
  the song list, albums, playlists and the lyrics, synced; the card's buttons and cover are Mixtape's then. Another
  player's song: the usual view, with a Mixtape button to open the player anyway. Needs Mixtape 0.23 ("Control from
  other apps" on - Settings › Safety, on by default); a Mixtape widget on your watch turned into Now playing.
- Your Tapo bulb without Lumos: OrbitOverlay goes straight to the bulb by itself, with the account Hexpad or Lumos
  keeps; with neither, "Go direct" asks for it in the desktop window. Only the bulb's key is kept, never the password.
- The light by itself (its opened view, Auto): on when SteamVR starts, dimmed while theater mode plays (its brightness
  back after), and if you like, the colour of the cover playing. A 1x1 light opens on a tap; its switch is inside.
- New widget: CPU time - how much CPU time the game takes a frame. Over the frame's budget, the CPU holds it back.
- Eye cursor (VRChat > Eye cursor): "On click" - the laser jumps to where you look as you click; "Follow" - on the
  monitors the cursor follows your eyes, smoothed, with no pointer line; your hand takes over everywhere else.
- Pull a window off a monitor: drag it past the edge into the air and it floats as a panel of its own (Windows >
  "Pull windows off a monitor").
- A friend joining your instance buzzes the watch (VRChat > "Buzz for friends").
- The Cyber watch boots every time you look at it - quicker when you look back within 20 s - and starts once the
  watch is really in view, not while your wrist is still turning up.
- The laser no longer jumps up onto a screen: with Virtual Desktop's controllers their aim pose drops out now and then,
  and for that frame the beam used the controller's raw pose, 10-17 degrees off.
- The theater bar under the middle screen opens only when the laser stays at the screen's bottom a moment: passing it
  on the way down to the keyboard no longer pops it up.
- Smoother monitors: a captured frame goes back to Windows at the next poll instead of waiting for its copy (up to
  4.6 ms a poll in VR); the SteamVR dashboard tab is drawn once beforehand (its first draw stuttered).
- OSC: "Orbit/Style" (1 Modern ... 7 Cyber) for avatars that dress in OrbitOverlay's style.

## 1.15.1 | Smoother: nothing holds the overlay up
- The watch comes into view without a hitch: the volume and the microphone are read in the background (a call to Windows'
  audio took up to 14 ms of its first frame).
- The volume mixer works in the background: in VR it no longer held OrbitOverlay up for ~9 ms every second or two.
- The laser's mouse and the keyboard's keys go to Windows on a thread of their own: an app hooked into the mouse that
  answers slowly no longer holds the overlay up (4-10 ms a time).
- Your settings are saved in the background (a save held it up for 13-16 ms, the first one 49 ms).
- The first look at the watch and the first notification after OrbitOverlay starts no longer stutter: both are drawn
  once beforehand, with your data.
- The log's own measuring no longer takes 7-15 ms every 10 s; a "spike:" line in it says where the slowest frame of each
  10 s went.

## 1.15.0 | New widgets, gaze focus, eye tracking, a theater for every style
- New watch widgets: Photo (your newest VRChat photos), Weather, Folder (widgets grouped behind one card), Friends
  online and Session recap (from VRCX), On this day (a photo from a year ago), Temperatures (CPU and GPU, with a hot
  alert), Light (your Tapo bulb - through Lumos, or straight to the bulb: "Go direct" in the editor), RGB (Prisma)
  and Avatar toggles (the avatar you wear: its toggles, numbers and sliders, sent to VRChat over OSC).
- The editor's widget list has categories and a search (type in the desktop window).
- Gaze focus (Desktops > "Focus the monitor you look at"): the monitor you look at is full size, the others tuck in
  small beside it - a row of three is a lot narrower. It follows your look quickly; "Laser too" off = only the look
  moves it, not the lasers.
- Eye tracking (VRChat > Eye tracking): with Virtual Desktop's eye tracking ("Forward tracking data" on), your eyes
  drive gaze focus, show the watch only when you look at it, give the monitor you look at its full frame rate, and can
  dim the monitors you are not looking at. Without it, everything goes by your head as before.
- Theater mode: an Ambilight glow round the screen in its picture's colours; a backdrop of its own in every style (a
  dark cinema hall, Windows 95's starfield, an XP night over the hills, 7's glass ribbons, a calm Mac night, green
  phosphor); Auto theater starts it when a video goes full screen (Layouts > Theater mode, off by default).
- Cyber's night city lives: windows light up and go dark, a sign buzzes now and then, antennas blink, cars and a drone
  glide along the skyline; the neon horizon breathes with the sound and a spark runs round it as the city powers up.
  Its floor grid is only in front of you and only a short way down, smooth - no more low-poly edges.
- The Cyber theater bar is a media console: what is playing, its progress, play / pause and 10 s back / forward.
- Recenter puts the keyboard under the bar too, and in theater under the big screen.
- Faster: the Modern keyboard draws 6 times faster at rest, the settings panel only redraws when something on it
  changes, coming into theater no longer stutters, and the panels make far less garbage.
- Lighter while nothing shows: with every panel away OrbitOverlay reads the controllers less often, leaves the GPU's
  high priority to the game and does next to nothing (~0.1 ms a frame); the animations start sooner.
- The laser's cursor changes shape (arrow, I-beam, hand) without a hitch: each shape is drawn once and kept.
- Your settings from the version before are kept as config.backup-<version>.json after an update.
- Fixed: the light widget said "bulb not reachable" when Lumos was not running; Cyber's skyline flickered and moved
  with the screen; the 1x1 analog clock and some small notes were off on coloured cards; Hungarian words cut short.

## 1.14.1 | Notifications opened, a night city for Cyber's theater
- The Notifications widget opens into a big view like the others: the last notifications, newest first, with where
  they came from and when; the stick scrolls, Clear empties the list. Every style draws it its own way (the retro ones
  as an inbox window, the Terminal as a log).
- Cyber: the opened clock is a real HUD (the yellow time card, the dial, the date, the day so far, time in VR, a timer),
  and so are Now playing, the frame rate and the system views.
- Theater mode: the dimming goes all the way round you and fades out softly above and below - no edge to see. In
  Cyber it is a night city: a neon horizon, a synthwave floor, a lit skyline with a retro sun, powering up as the
  screen comes in.
- Recenter puts the keyboard in the middle under your monitors (also when it is hidden).
- Cyber is a lot lighter: its keyboard draws about 15 times faster, its settings twice as fast, with livelier HUD
  animations (key presses, buttons, switches, tab changes, the theater lock-on). Every panel saves a little time too.
- Fixed in Magyar: the 12-hour clock's "du." and the time card's seconds label.

## 1.14.0 | Magyar, a volume mixer, alerts and a real Cyber HUD
- Settings > General > Language: English or Magyar, in every style.
- The Windows volume works in VR: with Virtual Desktop the apps follow the Windows slider, the volume keys and
  Hexpad's knob, each keeping its own balance (Wrist > "Windows volume in VR" turns it off).
- A new Volume mixer widget: the apps playing, each with its own slider and a tap on its icon to mute; opened, it is
  the whole mixer (in the retro styles the Windows 95 Volume Control).
- Alerts: a card and a buzz in the controller when a battery runs low (and, if you turn it on, when the frame rate
  stays low for 10 s) - Settings > General > Alerts.
- B / Y twice on an OrbitOverlay panel shows the keyboard (or pins the watch) - Settings > VRChat.
- Per game layouts: when a SteamVR app starts, OrbitOverlay can switch to a layout and a watch page of your choice.
- Share a watch page: save it as a file or copy it as text (it fits a Discord message), and add one from a file or the
  clipboard - the editor's share button.
- Cyber: the settings, the keyboard, the panels and every watch face are now a real HUD, with its own animations for
  the menu, the monitors, theater mode and the keyboard; the Look tab shows only what Cyber uses.
- No Windows frame on the settings window in any style: it draws its own, with its own minimise and close.
- The widgets in the editor in ABC order; the page dots in a strip of their own under the cards.
- The new logo is now also on the SteamVR dashboard button, in the settings and in the installer.
- Fixed: "Default look" could put the pink default colours back over your own after an update; the microphone and
  the volume could stop working after an audio error; "What's new" sat on "Check for updates".

## 1.13.1 | Cyber in every style list
- The Style list in the Windows 7, Classic Mac and Terminal settings now offers Cyber too (it had six styles
  there).

## 1.13.0 | Seven styles, all of them moving
- Settings > Look > Style has five new styles besides Modern and Windows 95: Windows XP, Windows 7, Classic Mac, a
  green Terminal and Cyber. Each one draws the watch, the settings, the keyboard, notifications, the screen bar and
  the Room and Hexpad views the way that system really looked.
- Windows XP: Luna windows, Tahoma, green progress blocks; opened widgets become Date and Time Properties, Task
  Manager and Windows Media Player; notifications are tray balloons.
- Windows 7: glass windows, the Control Panel look, the On-Screen Keyboard and the Windows 7 Minesweeper.
- Classic Mac: platinum windows with Chicago and Geneva type; the room is a Finder list, the screen bar a Control Strip.
- Terminal: green phosphor with scanlines, a BIOS-style setup screen and Unix broadcast messages.
- Cyber: a sci-fi HUD with yellow tags, cut corners, segmented bars and a glitching time card.
- Every style has its own animations: Cyber boots its HUD, Terminal switches on like a CRT, the Mac zooms its
  windows, XP and Windows 7 fade and glow, Modern springs and slides. Windows 95 stays as still as it was.
- Settings > Look > Motion: Full, Reduced (short transitions only) or Off (nothing moves).
- A new OrbitOverlay icon on the desktop, the taskbar and the tray.
- Fixed: the microphone widget no longer gives up after an audio error.

## 1.12.3 | Smooth Hexpad on the watch
- Hexpad's keys and knobs on the watch now move as smoothly as Hexpad sends them, instead of a few times a second.

## 1.12.2 | Room and Hexpad open on the watch
- The VRChat room widget opens right on the watch: tap it and it grows into the list of who is in the world, your
  friends, how long you have been there and who left lately (the stick scrolls). No separate window any more.
- The Hexpad widget opens on the watch too: tap it and it grows into the whole dock - keys to press, knobs to drag
  and the page you are on.

## 1.12.1 | Volume in VR with Virtual Desktop
- The watch's volume now works with Virtual Desktop's speakers. That device ignores Windows' own volume (the Windows
  slider does nothing there either), so the watch sets the volume of every app playing on it instead - one level for
  all of them, and an app that starts playing later gets it too.
- The Microphone widget works with Virtual Desktop's microphone.

## 1.12.0 | Watch pages, new widgets and clock designs
- Your custom watch face can have several pages. Swipe sideways with the laser or tap the dots at the bottom (in the
  Windows 95 style: the page buttons along the bottom).
- Two new pages, VRChat and Performance, come after your own face, which stays exactly as it is. A copy of your
  settings is saved first. Add, remove and edit pages in the watch editor; a page can also use a 4 x 3 grid with
  bigger cards.
- New widgets: Microphone (tap to mute), Notifications (the last ones you got), Button group (several buttons in
  one card) and Minesweeper - a small tile that grows into the game when you tap it. In the Windows 95 style it is
  the real 1995 Minesweeper.
- Clock designs: the time can be Flip, Outline, Stacked, Segment or a Words clock, and the analog clock Squircle,
  Classic, Minimal, Roman or a Swiss station clock. New 1 x 1 analog clock, like the macOS widget clock.
- Time, date, calendar and time in VR are redesigned, with new sizes (time 1 x 1 and 2 x 2, date 1 x 1), a week strip
  and a month grid. Seconds tick exactly on the second.
- Now playing shows how far the song is and takes its colours from the album art; the frame graph shows the last
  30 seconds with the 1% low.
- Settings > Look > Font: pick the typeface of the modern style.
- The bar under the monitors stays under the middle one, and it has a keyboard button.
- Fixed: a window can be dragged from one monitor to the next again; moving the settings window from VR no longer
  freezes everything; VRChat gets the controllers back sooner after you switch the overlay off.
- The installer download is about a third smaller (49 MB instead of 76 MB).

## 1.11.0 | A look for every widget
- Each widget on the watch can have its own design: Tint, Solid, Two-tone, Header, Outline or Glass, or the normal
  card.
- Pick a colour for each widget: Auto or one of 13 colours. Two-tone also takes a second colour, or makes a matching
  one for you.
- In the watch layout editor, select a widget to see the Style and Colour choices with small previews. "Use on all
  widgets" copies the look to the whole face.
- Text stays readable on every colour: the watch picks light or dark text for you. Warnings show as a small badge, so
  they never vanish on a red or amber card, and switched-on buttons always look different from switched-off ones.
- Cards have a soft light along the top for a bit more depth. A widget's own colour also carries into its opened view.
- Night mode dims the new colours too. The Windows 95 style is unchanged.

## 1.10.1 | Fix: starting after the update to 1.10.0
- The first start after updating to 1.10.0 stopped with an error while switching your colours to Bento. Fixed;
  your settings were not changed by it.
- This "What's new" also lists what 1.10.0 brought, since that version never got to show it.

## 1.10.0 | A new look: Bento
- The watch is redesigned: dark navy cards, small uppercase captions, big bold numbers with their units, a pink
  accent, and clear colours for state (green ok, yellow look, red act) and for data (purple CPU, blue memory).
- Your colours switch to the new Bento theme once. Your old theme is still one click away on the Look tab.
- Buttons on the watch carry their names, and a switched-on button is filled with the accent.
- Every watch widget is easier to read in VR: nothing smaller than 15 px, and every value on a small card is the
  same size.
- Battery colours are calmer: green above 30%, yellow from 16 to 30%, red at 15% and below.
- The watch draws faster than before the redesign.

## 1.9.4 | Dragging with two lasers on one screen
- While you hold the trigger on a screen, that screen keeps your laser even past its edge, and the cursor stays on
  the edge. Dragging a window to the very top of a monitor now snaps it full screen.
- The other hand can no longer take the mouse in the middle of a drag (it used to jump to the other laser when the
  dragging one went past the edge or held still).

## 1.9.3 | What's new, after every update
- After an update, a "What's new" window lists what changed since your old version: in VR it appears in front of
  you, on the desktop in the settings window. OK closes it in both places.
- Settings > General > What's new opens it again at any time.

## 1.9.2 | The volume widget turns the device you hear in VR
- The volume widget follows the same default device as the Windows volume icon, checks it every second and
  switches at once. In VR that is Virtual Desktop Audio; before, it kept turning the previous device.
- The log names the device it controls, and says so if a device ignores a new level.

## 1.9.1 | Overlays update at your headset's rate
- OrbitOverlay used to update once per game frame, so whenever the game dropped a frame, the cursor, a dragged
  panel, mirrored video and the watch skipped it too. It now runs on its own clock at the headset's refresh rate.
- An update reaches your eyes about half a frame sooner on average.
- No more ~35 ms pause when SteamVR doesn't signal a frame in time.

## 1.9.0 | A bar under your screens
- Point at the lower part of a monitor or window and a bar appears under it: a Theater button, plus Dim, Size
  and Curved for theater mode.
- In theater mode the bar under the big screen switches monitors and changes the same settings live.
- The settings are also under Settings > Layouts > Theater mode, where the bar can be turned off.

## 1.8.2 | Theater mode: smoother switching
- The big screen always goes in front of the middle of your monitors.
- Monitors off to the side fade in and out in place instead of gliding across the room.
- Switching monitors is a real cross-fade, and the monitor you switch to shows what is on it now.

## 1.8.1 | Theater mode fix, smoother animations
- The theater screen appears where your monitors are, not where you looked when you tapped the watch.
- The dim behind the theater screen is a wall behind the screen, so it can never cover it.
- The watch animates at your headset's refresh rate, and draws about a third faster.

## 1.8.0 | Theater mode
- A Theater watch button turns the monitor or window you used last into one big curved screen in front of you.
  The other panels and the keyboard step aside and the world dims behind it.
- Grab it to move it, use the stick or both hands to size it. Tap again and everything goes back.
- Point at the screen for a switcher under it: one button per monitor and window, and Exit.

## 1.7.1 | The cursor no longer jumps to the centre
- With "Keep clicks from the game" on, VRChat re-centred its cursor whenever the laser crossed a panel edge.
  The game now gets its input back once, when you are done.

## 1.7.0 | Orbit is now OrbitOverlay
- Same app, new name. Your install, shortcuts and settings move over by themselves.
- Who is in the room (VRChat): a panel with everyone in your instance, friends and starred people first, and a
  card when one of them comes or goes.
- Status line: your chatbox shows what you are listening to, the time and your time in VR (needs OSC on).
- No stray clicks in the game while a laser is on an OrbitOverlay panel.
- Hexpad stream dock: the knobs are sliders, and the keys are sharper.

## 1.6.0 | Your stream dock in VR
- An Ajazz AKP03 dock run by Hexpad appears as a panel you can place over the real one: keys, buttons and knobs
  exactly as they look now, pressed and turned with the laser.
- A Hexpad watch widget shows the keys live.

## 1.5.2 | Plain lines instead of rings
- Every value in the Modern style is a big number over a plain line in your accent colour.
- A full visual pass over every widget, size and opened view in both styles.

## 1.5.1 | Everything fits
- Nothing sticks out of a widget any more; every widget at every size is now checked automatically.

## 1.5.0 | Your own watch face
- Put widgets anywhere on a 6 x 4 grid: time, date, calendar, analog clock, timer, stopwatch, batteries, now
  playing, volume, performance, frame graph, CPU, memory and every watch button.
- Tap a widget to open it big, with more to see and to control.

## 1.4.0 | Windows 95 style
- An optional Windows 95 style for the settings, the watch, the keyboard and the notifications, drawn at their
  original pixel size and enlarged without smoothing.

## 1.3.3 | Settings stay private
- Opening the settings panel no longer counts as "an overlay is open" for avatar add-ons like DXOverlay.

## 1.3.2 | A watch that stays put
- Wrist > Lock position: the grip no longer moves or resizes the watch by accident.

## 1.3.1 | Says hello after an update
- After an update a card in VR tells you so.

## 1.3.0 | Your desktop in orbit
- The first public release: a watch on your wrist, your monitors and single windows as curved screens with a
  laser mouse, a VR keyboard, layout profiles, night mode, notifications and in-app updates.
