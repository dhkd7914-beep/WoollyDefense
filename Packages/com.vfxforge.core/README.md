# VfxForge

A pipeline that describes game VFX as JSON, then bakes, shoots and measures them inside the engine. The same JSON is read by two engines: Unity and Unreal.

It is built to be driven by an AI agent (Claude Code, Codex and similar coding agents). A person writes the order in plain words and judges the resulting video and contact sheets. Every command therefore answers in JSON, and a failure returns `error` plus the `path` of the thing to fix.

Version 0.8.2. This is a personal tool published as-is, so read [Known limits](#known-limits) first. 한국어: [README.ko.md](README.ko.md)

## Layout

The repository has three parts.

| Part | Folders | What it does | State |
|---|---|---|---|
| Unity backend | `Editor/`, `Runtime/`, `Shaders/`, `Textures/`, `Tests/` | UPM package `com.vfxforge.core`. Bakes recipes into particle prefabs, shoots them on a preview stage, measures brightness, coverage and timing | Main path. Has tests |
| Unreal backend | `Unreal~/` | Python that maps the same JSON to Niagara, Level Sequencer and Movie Render Graph, talking to the editor over the official Unreal MCP | Experimental. The top of [Unreal~/README.md](Unreal~/README.md) says how far it goes |
| Engine-free tools | `Tools~/` | Python and Blender scripts that make source material (pattern textures, smoke and fire simulations, meshes), the sound synthesizer `sfx.py`, and the purchased-asset index `catalog.py` | Each script runs on its own. See [Tools~/README.md](Tools~/README.md) |

Unity ignores folders whose names end in `~`. That is why the Unreal code, Python tools, documents and samples can live inside the package without ending up in a game build.

Also here: `Samples~/` (sample recipes, scenes and IlluGen graphs), and `Documentation~/` (agent guide and knowledge base).

## Files it works with

| File | Location (in a Unity project) | Meaning |
|---|---|---|
| Recipe | `Assets/VfxForge/Recipes/*.json` | One effect, built by stacking layers. There are 15 layer kinds: arc, burst, crystal, decal, decal-strip, flash, light, mesh-fx, ring, screen, shape, shatter, stroke, trail, umbra |
| Look | `Assets/VfxForge/Looks/*.json` | Colour, texture and intensity. A recipe writes slot names such as `"color": "core"` and the look supplies the actual colour, so one effect can be reskinned gold or ink |
| Set | `Assets/VfxForge/Sets/*.json` | Rules that pick a recipe for each motion event (swing, thrust, foot plant, landing and so on). This is what a game ships |
| Scene | `Assets/VfxForge/Scenes/*.json` | Actors, clips, cameras, effects and hit-stops on a timeline. Shot to video for review |
| Profile | `Assets/VfxForge/profile.json` | Project settings (folders, cameras, ground, colour names). Optional; defaults apply without it |

## Install

### Unity

Requires Unity 6000.3 or later and URP 17.3. Video output needs `ffmpeg` on PATH; sound needs Python 3 with numpy and scipy.

1. Add one line to `dependencies` in `Packages/manifest.json`.

   ```json
   "com.vfxforge.core": "https://github.com/iamnotarobotmaybe99-cyber/vfxforge.git"
   ```

   If you downloaded the repository, `"file:<folder>"` also works.

2. There are two ways to send commands.
   - To a running editor: with the `com.unity.pipeline` package and the `unity` command-line tool, use `unity command vfx <name> ...`. This is the fast path for agents.
   - Without a running editor: `Unity -batchmode -projectPath <project> -executeMethod VfxForge.Editor.Batch.Run -vfx <name> ... [--result out.json]`. Only these commands are available: `doctor`, `list`, `layer`, `check`, `try`, `snap`, `measure`, `build`, `build-all`, `shot`, `seq`, `seq-bench`, `compose`, `flow`, `flow-exchange`, `flow-library`. Three are spelled differently here: `build --all` is `build-all`, `seq --wall` is `seq --clock wall`, and `flow-exchange --water-only` is `--solo water`. Calling it with an unknown name prints the list.

3. **Before the first run, check the project.** `doctor` reports one line per requirement (editor state, URP, package shaders, project files, ffmpeg, python) with a fix for anything that is not ready. `--starter` first copies the smallest working kit into the project: a profile (colour slots and a close camera), one look with its four textures, the 14 archetypes and two recipes. It never overwrites an existing file.

   ```powershell
   unity command vfx doctor --starter --project-path <project> --caller plugin --skill unity-pipeline
   ```

   Go on only when the result says `ready: true`. A `fail` blocks baking or shooting; a `warn` limits one feature (no ffmpeg means no video, for example) and says which.

4. Run the first effects. They need no character and no purchased assets. Details: [Samples~/Starter](Samples~/Starter/README.md).

   ```powershell
   unity command vfx try --name fx_starter_hit --project-path <project> --caller plugin --skill unity-pipeline
   unity command vfx try --name fx_starter_arc --look starter --project-path <project> --caller plugin --skill unity-pipeline
   ```

   The second one extends an archetype. Archetypes write colours, textures and intensities as slot names, so they need `--look`.

Preview capture was unstable under DirectX 12 at one point, so the capture editor has been run with `-force-d3d11`.

### Unreal

Requires Unreal Engine 5.8 or 5.9 and Python 3.

```powershell
python Unreal~/vfx_ue.py engines
python Unreal~/vfx_ue.py mcp-setup --project <unreal project folder> --port 8000
python Unreal~/vfx_ue.py check --file a_slash_arc --event swing
```

Recipe checking (`check`) and editor connection (`mcp-setup`, `mcp-ping`, `mcp-tools`) are safe to rely on. Baking to Niagara and shooting through Sequencer (`compile`, `bake`, `run-scene`) have not been tested as much as the Unity side.

## Common commands

Unity commands all take the form `unity command vfx <name> --project-path <project> --caller plugin --skill unity-pipeline`.

| Command | What it does |
|---|---|
| `doctor [--starter]` | Preflight: is this project ready, and what to fix. `--starter` installs the first-run kit |
| `try --name <recipe> [--look <look>]` | Bake, shoot and measure one recipe. `--look` resolves slot names |
| `check --name <recipe>` / `check --set <set>` | Rule check. Reports what is wrong, with `path`, before baking |
| `layer --kind <kind>` | Keys and defaults a layer kind accepts |
| `shot --file <scene>[,<scene>…] --video` | Shoot a scene. Several scenes give a stacked comparison sheet |
| `approve --file <scene>` | Lock the chosen take. Verifies by hash that scene and recipes match what was shot |
| `motion --rig <character> --clip <FBX>` | Extract events (swing, thrust, plant…) from a clip |
| `bind --rig --clip --set [--look]` | Apply a set to a clip and output video and measurements |
| `build --name` / `build-all` | Bake prefabs for the game |
| `archetypes`, `template --name` | Starting-point recipes and scene templates |
| `assets-fix`, `profile`, `prefab-size` | Convert purchased assets to URP and measure their length, size and colour |

The full list and keys are in [Documentation~/kb/reference.md](Documentation~/kb/reference.md). The working order is in [Documentation~/guide.md](Documentation~/guide.md).

## Using it in a game

- To play one baked prefab, call `VfxForgePool.Play`. It reuses instances and returns them when the particles are gone.
- To spawn effects from animation, add `VfxMotionBinder` to the character and give it the baked set (`<output>/Sets/<set>@<look>.asset`) and the motion tracks. Hits arrive through `OnHit`; hit-stop, shake and sound values arrive through `OnSpawn` for the game to apply.
- To bake a whole folder before a build, call `Forge.BuildAll`.

Steps and lessons from a real integration are in [Documentation~/kb/game-binding.md](Documentation~/kb/game-binding.md).

## Working with IlluGen

JangaFX IlluGen (a node-based texture and mesh generator) can be used as a material source. An IlluGen graph exports things like fragment boundaries, grain or refraction maps; VfxForge imports them into Unity and wires them to materials and prefabs. **The IlluGen free trial is enough to try this integration.**

- `Samples~/IlluGen/` holds 24 graphs. Each `*.bindings.json` lists which graph output feeds which material slot.
- `Tools~/dev/illugen-study.ps1` (PowerShell 7) runs the whole loop: render the graph → verify output hashes → import into Unity → build the prefab → shoot the same scene with the old and new versions → comparison video. Textures are not regenerated when the hashes match.

  ```powershell
  $env:VFXFORGE_PROJECT = '<Unity project folder>'
  $env:VFXFORGE_UNITY = '<path to Unity.exe>'
  & ./Tools~/dev/illugen-study.ps1 -Set resonance -Control chime-resonate -Variant chime-fracture
  ```

- You need: IlluGen installed (trial or licensed), IlluGen MCP 0.1.1 at `%LOCALAPPDATA%/VfxForge/illugen-mcp-0.1.1`, ffmpeg and Python. Close the Unity project used for capture first.

About the trial (checked on the JangaFX site on 2026-12-18):

- [Trial download](https://jangafx.com/software/illugen/try). The period starts at first launch. Launch coverage said 14 days while the [end-user license agreement](https://jangafx.com/legal/end-user-license-agreement) says 30, so go by what the site states when you download.
- The agreement says exports made under a trial **may not be used commercially** unless a license is purchased, and exporting stops when the trial ends.
- So use the trial to decide whether this integration fits your work, and re-export anything that ships in a game under a paid license.
- This repository contains no IlluGen output (PNG or OBJ). Only the graph files are here; export them with your own copy.

Everything basic in the package (recipes, baking, shooting, measuring) works without IlluGen. Only some of the samples below need it.

## Known limits

**Works out of the box.** The foundation that reads, bakes, shoots and measures recipes, looks, sets and scenes; the 15 layer kinds; checking and approval; the game runtime (`VfxForgePlayer`, `VfxForgePool`, `VfxMotionBinder`). The pattern textures in `Textures/` are all generated by `Tools~/art/patterns.py`.

**Needs material you supply (samples).** Most `…Build.cs` and `…Stage.cs` files in `Editor/Preview/`, and most `Tools/VfxForge/Build …` menu items, were written to build one specific scene. They need the following in the project and stop with a message naming what is missing.

- A humanoid character FBX at `Assets/RefScene/MH/Hero_FullBody.fbx`. The original was exported from MetaHuman and cannot be redistributed, so it is not included. Use your own Humanoid character.
- IlluGen output under `Assets/VfxForge/Art/IlluGen/<name>/`. The scene key `bladeLight` also needs the two maps exported by the `edge.json` graph.
- Purchased assets. `Samples~/Combat`, `Samples~/Briefs`, `Samples~/Flow`, `Samples~/Scenes/t_cast*.json` and others point at paid motion and effect packs under `Assets/Bought/…`. The packs are not included. Replace the paths with your own assets and use the files as templates.


**Not included.** Purchased assets, other people's images or video, IlluGen and EmberGen output, the Unreal test projects, trial records and trial video.

## Documents

| Document | Contents |
|---|---|
| [Documentation~/guide.md](Documentation~/guide.md) | User guide: from an order to a game, handling purchased assets and references |
| [Documentation~/AGENT.md](Documentation~/AGENT.md) | What an AI agent reads first (Korean) |
| [Documentation~/kb/reference.md](Documentation~/kb/reference.md) | All commands and keys (Korean) |
| [Documentation~/kb/](Documentation~/kb/) | Rules (`rules.md`), lessons (`lessons.md`), combat direction (`combat.md`), review page (`review.md`) |

## License

MIT. Use, change and redistribute it freely, including commercially; keep the notice in [LICENSE.md](LICENSE.md). The bundled sample textures and meshes were made with this package's own tools and fall under the same license.

Depends on Unity URP and Newtonsoft Json (Unity package); optionally Timeline, Cinemachine, VFX Graph and `com.unity.pipeline`. External tools are Blender, ffmpeg and IlluGen (optional), each under its own license.
