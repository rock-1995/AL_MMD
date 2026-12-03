# AL MMD

Plays MikuMikuDance motion files in AmanatsuLocation. Requires BepInEx 6 IL2CPP.
AL Heels is optional and provides heel support.

The song menu also requires the AL IMGUI patcher from [AL BepisPlugins r21.1.4.1](https://github.com/IllusionMods/BepisPlugins/releases/tag/r21.1.4.1).
Place `AL_IMGUIModule.Il2Cpp.CoreCLR.Patcher.dll` in `BepInEx/patchers/`
for its text fields and scroll views.

![Three performers in an AL MMD dance scene](docs/images/mmd-preview.png)

Extract the release ZIP into the game folder. Put each song in its own folder under
`BepInEx/plugins/AL_MMD/Songs` with `motion.vmd` and an audio file named `music.wav`,
`music.flac`, `music.mp3`, `music.ogg` (Vorbis), `music.m4a`, or `music.aac`. If a
folder contains several, the plugin uses the first format in that list. FLAC, MP3,
M4A and AAC are decoded by Windows Media Foundation. The included Xiph libraries
decode Ogg Vorbis. Add `camera.vmd`
for a recorded camera. Without it, the plugin shows a notice while preparing and
uses the free camera for that dance. You can also turn on the free camera in the
song menu. Press **D**
to open the menu or stop playback. **G** cycles gaze modes.

VMD files default to 30 FPS. Put the source rate before the extension, for example
`motion_60FPS.vmd`, `motion_2_60FPS.vmd` or `camera_60FPS.vmd`. Each file,
including a separate face or lips track, uses its own rate.

For Float FOV cameras, keep the `FOVMOD` tag in the filename, for example
`camera_FOVMOD.vmd` or `camera_FOVMOD_60FPS.vmd`.

Enter the performer count in the song menu, or use the minus/plus buttons (minimum
1, no fixed six-person limit). Scroll the performer list to select each slot.

For separate performer motions, use `dancers/<part>/motion.vmd` inside the song
folder. During playback, the free camera uses the game's HScene controls. Drag
with the left button to orbit, drag with the middle button to pan, or scroll to
zoom. Press **R** to return to the starting view in front of the center performer.

The [example layouts](examples/Songs) use empty placeholder files for single and
multiple performers. Replace the placeholders with your own files before copying
a song folder into the plugin's library.

Build with `dotnet build src/AL_MMD.csproj -c Release -p:GameDir=<game directory>`.
