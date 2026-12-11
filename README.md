# AL MMD

Plays MikuMikuDance motion files in AmanatsuLocation. Requires BepInEx 6 IL2CPP.
AL Heels is optional and provides heel support.

The song menu also requires the AL IMGUI patcher from
[AL BepisPlugins r21.1.4.1](https://github.com/IllusionMods/BepisPlugins/releases/tag/r21.1.4.1).
Place `AL_IMGUIModule.Il2Cpp.CoreCLR.Patcher.dll` in `BepInEx/patchers/` for its text
fields and scroll views.

![Three performers in an AL MMD dance scene](docs/images/mmd-preview.png)

Extract the release ZIP into the game folder. Give each song a numbered folder
such as `BepInEx/plugins/AL_MMD/Songs/01_MySong/`. The plugin reads the folder
directly. Put `motion.vmd` inside it with an audio file named `music.wav`,
`music.flac`, `music.mp3`, `music.ogg` (Vorbis), `music.m4a`, or `music.aac`. If a
folder contains several, the plugin uses the first format in that list. FLAC, MP3,
M4A and AAC are decoded by Windows Media Foundation. The included Xiph libraries
decode Ogg Vorbis. Add `camera.vmd`
for a recorded camera. Without it, the plugin shows a notice while preparing and
uses the free camera for that dance. You can also turn on the free camera in the
song menu. Press **D**
to open the menu or stop playback. **G** cycles gaze modes.

Songs can also be listed in UTF-8 text files, without renaming or copying their
assets. Put `01_SongName.txt` beside the numbered song folders in the library,
or put `path.txt` inside an existing song folder. Both use the same format:

```text
# Role = file path | optional VMD tags
motion = E:\Dance files\dance.vmd | 60FPS
camera = E:\Dance files\view.vmd | FOVMOD | 60FPS
music = E:\Dance files\song.wav
model = E:\Models\source.pmx
```

`01-SongName` and `01-SongName.txt` also work; keep the two-digit prefix. A named
TXT is a complete song entry. A folder's `path.txt` overrides the listed roles;
unlisted roles still use that folder's normal files. Relative paths are resolved
from the TXT's location. Spaces and non-English characters are supported, and
paths may optionally be enclosed in double quotes. Blank lines and lines starting
with `#` are ignored. The same role listed more than once uses its last line.

Roles are `motion`, `face`, `lips`, `camera`, `music`, and optional reference
`model` (PMX/PMD path or a numeric reference height). Add matching suffixes for more performers: `motion_2`, `face_2`,
`lips_2`, `model_2`, etc. Missing face/lips tracks keep the existing motion fallback.
For `dancers/<part>` layouts, a `path.txt` inside that part overrides its files.
Listing motions in the song-level `path.txt` selects the numbered motion layout
instead of the `dancers` subfolders.

If the reference height is already known, replace the model path with the number:

```text
model = 16.364059448242188
model_2 = 17.5
```

The number is the source model's `首` (neck-root) rest Y coordinate measured from
its model origin, in the same units as its VMD translations. It is not full body
height or a value in centimetres. Use a finite positive number and a decimal point.
This works in named song TXT files and `path.txt`, including per-dancer folders.
The number supplies the same reference height as PMX/PMD; arm geometry then comes
from the configured fallback model. A numeric `model` entry takes precedence over a local
`motion.pmx`/`motion.pmd`. Each numbered performer can use its own number or path.

VMD tags use `60FPS` (or another positive rate, including decimals) and `FOVMOD`.
Separate tags with `|`, spaces, or commas. Filename tags still apply when a TXT
does not specify them; an explicit FPS tag overrides the filename's rate. Tags
apply separately to each motion, face, lips, or camera file. Reopening the song
menu discovers new TXT entries, and selecting a song rereads its paths and tags.

Motion translations and camera lengths use the same conversion. Without a source
model, the configured fallback model supplies the reference. Optionally put a
matching `motion.pmx` or `motion.pmd` beside `motion.vmd`. The plugin then compares
the source model's `首` (neck-root) rest height with AL's `cf_j_neck` rest height,
using the top of the torso on both skeletons. Head and shoulder shapes are not
used for model-based scaling. The AL reference height includes footwear lift
before the ratio is calculated; no additional camera-height offset is applied.

Models match the motion role name: `motion_2.pmx` for `motion_2.vmd`, or
`dancers/<part>/motion.pmx` for that performer's motion. FPS filename tags do not
change the model name (`motion_60FPS.vmd` still uses `motion.pmx`). PMX takes
precedence over PMD if both are present. Only bone coordinates are read; textures
are unnecessary. Each specified model supplies its own skeleton. When no usable
model file is provided, `Retargeting -> FallbackModel` in `local.al.mmd.cfg` is used;
its default is `E:\mmd\CHARA MODEL\Project SEKAI 初音ミク\21_0001.pmx`.
Unreadable models generate a warning. Logs identify the selected or fallback reference
file, reference height, and final scale. VMD leg-length inference is no longer
used during playback.

Shoulder and arm retargeting uses the selected model's skeleton and keeps AL's
clavicle and arm connected without fixed angle limits. Finger motion retains the
0.4.25.3 correction. Original poses are restored when playback ends or is cancelled.

VMD files default to 30 FPS. Put the source rate before the extension, for example
`motion_60FPS.vmd`, `motion_2_60FPS.vmd` or `camera_60FPS.vmd`. Each file,
including a separate face or lips track, uses its own rate.

For Float FOV cameras, keep the `FOVMOD` tag in the filename, for example
`camera_FOVMOD.vmd` or `camera_FOVMOD_60FPS.vmd`.
The signed distance channel is interpolated first, then its magnitude is used as
the vertical FOV in degrees, matching Float FOV 2. XYZ gives the camera position;
orbit distance is zero. Negative values do not invert the camera or its image.

While choosing a dance location, select **Wood** or **Stone** and **Square** or
**Round** in the stage panel. Clicking a surface displays the stage immediately;
**No stage** returns to the original surface. These choices are remembered per map.
Preprocessing sizes the stage from the furthest horizontal foot position of all
performers, including formation offsets, plus 0.5 metres. Wooden posts and the
stone base extend into solid ground, including the seabed below water.
The stage top catches native **Normal** particle liquid, including liquid from
AL FluidContinuity. Square stages use two collision triangles; round stages use
an inscribed hexagon with four triangles. The small outer rim of the round stage
and the stage sides have no added liquid collision.

**Floor lanterns** has eight independent switches, arranged around the dance
center relative to performer facing. Each switch places a large native pool
lantern with warm ground lighting at that edge. Lanterns also work with **No
stage**. Their bases stay level with the performer's standing position and follow
the selected position, facing, height and fitted dance area. All switches default
to off and are remembered separately for each map. During location and stage
adjustment, these switches only record the selection. Lantern assets and lights
are loaded and displayed when dance preprocessing starts, then moved to the final
fitted edges when preprocessing finishes.

**Hide obstacles** is available at the pool, water cottage, shopping area,
waterfall, fountain plaza and spa. It clears the corresponding furniture, railings
or fountain together with their effects and shadows. At the shopping area it also
clears standing drink tables, trees, rocks, grass, shrubs and torches within or
overhanging the original outdoor seating area. Pool mats are hidden along with
the parasols and loungers; the remaining lanterns keep their lighting.
The plaza's fountain opening
is temporarily filled with matching floor. Turning the option off or ending the
dance restores the map.
Only the central plaza fountain is hidden; the small wall fountain keeps its
water and effects.

Enter the performer count in the song menu, or use the minus/plus buttons (minimum
1, no fixed six-person limit). New slots cycle through the characters already
loaded on the current map. For a group dance, click a slot to choose anyone from
the current save. Local characters appear first. Red names are on other maps.
After you choose a song, the plugin loads the selected guests before opening
location selection. Guests are unloaded when the dance ends or you cancel.

During location selection, the outfit menu lists performers by name and wraps
them into rows. Select a name to change that character. **Change outfits for all**
in the stage panel applies subsequent outfit changes to all selected performers;
it starts off. Outfit cards have separate **Face makeup**, **Body makeup**,
**Hair**, **Outfit**, and **Accessories** switches. Only checked parts are loaded.
Clothing visibility, accessory visibility, and restoring the original outfit
follow the same individual/all setting. Repeated slots for the same character
share one outfit.

For separate performer motions, use `dancers/<part>/motion.vmd` inside the song
folder. During playback, the free camera uses the game's HScene controls. Drag
with the left button to orbit, drag with the middle button to pan, or scroll to
zoom. Press **R** to return to the starting view in front of the center performer.

### Try the example songs

The [example library](examples/Songs) includes a four-second motion, camera and
audio demo. In the release ZIP it is under `BepInEx/plugins/AL_MMD/examples/Songs/`.
Copy the contents of that example library into your `AL_MMD/Songs/` folder, or
set the plugin's `Library` → `Directory` setting to the example library itself.
Open the song menu with **D**. Set the performer count to **2** to see both duet parts.

| Song entry | What to look for |
|---|---|
| `01_SinglePerformer/` | The folder supplies `motion.vmd`, `camera.vmd` and `music.wav` directly. |
| `02_TwoPerformers/` | The camera and audio sit at the top level. Each dancer has a separate `motion.vmd` under `dancers/01/` or `dancers/02/`. |
| `03_External Song.txt` | One TXT entry points to the solo demo's files. Replace the paths to use files from your own collection. |
| `04_PathFolder/` | The plugin reads the local `camera.vmd`. Its `path.txt` selects motion and music from the other examples. |

Build with `dotnet build src/AL_MMD.csproj -c Release -p:GameDir=<game directory>`.
