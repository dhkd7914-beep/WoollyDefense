using Unity.Pipeline.Commands;
using VfxForge.Editor;

namespace VfxForge.Cli
{
    /// 켜 둔 에디터가 받는 이펙트 명령: `unity command vfx <이름> --project-path <프로젝트>`.
    /// 일은 모두 Forge가 하고 여기는 인자를 넘기고 결과를 쓰기만 한다. 결과에 error가 있으면 실패로 끝낸다.
    static class VfxCommands
    {
        const string Group = "vfx";

        static ExitCode Out(CommandContext cmd, object r)
        {
            var err = r is Newtonsoft.Json.Linq.JObject jo
                ? (jo["error"] is Newtonsoft.Json.Linq.JValue jv ? jv.Value as string : null)
                : r is System.Collections.Generic.IDictionary<string, object> d
                ? (d.TryGetValue("error", out var e) ? e as string : null)
                : r?.GetType().GetProperty("error")?.GetValue(r) as string;
            cmd.Result.Write(r);
            if (err == null) return ExitCode.Success;
            cmd.Log.Error(err);
            return ExitCode.Failed;
        }

        [CliGroupCommand(Group, "Find Flow takes and failed attempts without opening their scenes.",
            Name = "flow-library", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode FlowLibraryList(CommandContext cmd,
            [CliArg("out", "Directory containing revision folders", Required = true)] string output = "",
            [CliArg("full", "Check all saved product hashes")] bool full = false) =>
            Out(cmd, Forge.Safe(() => new { entries = FlowLibrary.List(output,full) }));

        [CliGroupCommand(Group, "Export actual moving geometry and paired control frames into a fresh directory.",
            Name = "flow-exchange", Effect = CommandEffect.Additive)]
        internal static ExitCode FlowExchangeCapture(CommandContext cmd,
            [CliArg("file", "Flow source JSON", Required = true)] string file = "",
            [CliArg("out", "New capture directory", Required = true)] string output = "",
            [CliArg("water-only", "Omit the actors and blades")] bool waterOnly = false) =>
            Out(cmd, Forge.Safe(() => FlowExchange.Run(file,output,waterOnly)));

        [CliGroupCommand(Group, "Bind blade motion and flow, update linked beats and optionally film the result in a new take folder.",
            Effect = CommandEffect.Additive)]
        internal static ExitCode Flow(CommandContext cmd,
            [CliArg("file", "Source JSON path(s), comma separated", Required = true)] string file = "",
            [CliArg("out", "Destination for new takes", Required = true)] string output = "",
            [CliArg("shoot", "Film the resulting shots with sound")] bool shoot = false,
            [CliArg("full", "Include frame data")] bool full = false,
            [CliArg("revisions", "Film a new revision only if inputs changed")] bool revisions = false,
            [CliArg("clean", "Force a fresh revision")] bool clean = false) =>
            Out(cmd, Forge.Safe(() => FlowBuild.Run(file, output, shoot, full, revisions, clean)));

        [CliGroupCommand(Group, "Bake a recipe (all variants) into the work folder, render a contact sheet and measure it against the judge. Returns the sheet PNG path, per-variant measurements (late/early seconds, size difference to the judge, particles, draw calls) and timings. Unchanged recipes are not rebaked (skipped=true).",
            Effect = CommandEffect.Additive)]
        internal static ExitCode Try(CommandContext cmd,
            [CliArg("name", "Recipe file name without .json", Required = true)] string name = "",
            [CliArg("times", "Comma separated seconds to snap, e.g. 0,0.1,0.3 (default: profile times)")] string times = "",
            [CliArg("camera", "Camera preset name from the profile (default: first)")] string camera = "",
            [CliArg("scenario", "Scenario name, or all (default: first)")] string scenario = "",
            [CliArg("variant", "Only this variant id")] string variant = "",
            [CliArg("look", "Look name: resolves slot colours, textures and intensities (core, rim, smoke …). Needed for archetypes and recipes that extend them")] string look = "") =>
            Out(cmd, Forge.Try(name, times, camera, scenario, variant, look));

        [CliGroupCommand(Group, "Like try, but only renders the sheet (no measurement).", Effect = CommandEffect.Additive)]
        internal static ExitCode Snap(CommandContext cmd,
            [CliArg("name", "Recipe file name without .json", Required = true)] string name = "",
            [CliArg("times", "Comma separated seconds to snap")] string times = "",
            [CliArg("camera", "Camera preset name")] string camera = "",
            [CliArg("scenario", "Scenario name, or all")] string scenario = "",
            [CliArg("variant", "Only this variant id")] string variant = "",
            [CliArg("look", "Look name: resolves slot colours, textures and intensities")] string look = "") =>
            Out(cmd, Forge.Snap(name, times, camera, scenario, variant, look));

        [CliGroupCommand(Group, "Like try, but only measures (no sheet).", Effect = CommandEffect.Additive)]
        internal static ExitCode Measure(CommandContext cmd,
            [CliArg("name", "Recipe file name without .json", Required = true)] string name = "",
            [CliArg("scenario", "Scenario name, or all")] string scenario = "",
            [CliArg("variant", "Only this variant id")] string variant = "") =>
            Out(cmd, Forge.Measure(name, scenario, variant));

        [CliGroupCommand(Group, "Bake changed recipes, render and measure every hitstop (peak timing, flash length, blow-out, residue, flicker, clipping, character coverage). Each run writes Logs/VfxForge/shots/<scene>/<NNN> with sheet.png, hit_<k>.png, metrics.json, receipt.json and shot.mp4 with --video. An optional review block in the scene adds review/index.html with event stills, extra camera angles and a registered reference overlay. Returns findings and ready patches (file, path, from, to, why). Comma-separated --file renders several scenes and a compare.png.",
            Effect = CommandEffect.Additive)]
        internal static ExitCode Shot(CommandContext cmd,
            [CliArg("file", "Scene script JSON path(s), comma separated", Required = true)] string file = "",
            [CliArg("video", "Also write shot.mp4 with sound")] bool video = false,
            [CliArg("full", "Include every measured frame in the result")] bool full = false) =>
            Out(cmd, Forge.Shot(file, video, full));

        [CliGroupCommand(Group, "Compose combat beats or spell motifs. Write editable recipes and scenes, optionally render with sound.",
            Effect = CommandEffect.Additive)]
        internal static ExitCode Compose(CommandContext cmd,
            [CliArg("file", "Combat brief with beats or projectile brief JSON", Required = true)] string file = "",
            [CliArg("pick", "Only build this idea id")] string pick = "",
            [CliArg("plan", "Show ideas without writing files")] bool plan = false,
            [CliArg("shoot", "Render with shot after generation")] bool shoot = false,
            [CliArg("video", "Render with video and sound")] bool video = false,
            [CliArg("full", "Return all frame measurements")] bool full = false) =>
            Out(cmd, Forge.Compose(file, pick, plan, shoot, video, full));

        [CliGroupCommand(Group, "Record that the user approved a scene: copies the script, the recipes it uses (extends flattened), the sets and looks, the latest shot's metrics.json and the user's words into <approvals>/<yyyyMMdd-HHmm>_<scene>/approval.json. Run vfx shot first so the measurements come along.",
            Effect = CommandEffect.Additive)]
        internal static ExitCode Approve(CommandContext cmd,
            [CliArg("file", "Scene script JSON path", Required = true)] string file = "",
            [CliArg("note", "What the user said, verbatim", Required = true)] string note = "",
            [CliArg("accept", "Why the shot is approved although findings report errors (intended, e.g. a finisher that covers the screen). Recorded in approval.json with the errors")] string accept = "") =>
            Out(cmd, Forge.Approve(file, note, accept));

        [CliGroupCommand(Group, "List archetypes (proven starting recipes, Assets/VfxForge/Archetypes/a_*.json) and scene templates (Assets/VfxForge/Scenes/t_*.json), one line each: name, one-line summary, status.",
            Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Archetypes(CommandContext cmd) => Out(cmd, Forge.Archetypes());

        [CliGroupCommand(Group, "Show one archetype (its about: beat timings, knobs with ranges, sources) plus a ready recipe that extends it with only the knob values, or one scene template script.",
            Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Template(CommandContext cmd,
            [CliArg("name", "Archetype or scene template name", Required = true)] string name = "") =>
            Out(cmd, Forge.Template(name));

        [CliGroupCommand(Group, "Play an animation on a rig (Assets/VfxForge/Rigs/<rig>.json) and record its events (swing, thrust, hit, plant, dash, spin, land, charge) into Assets/VfxForge/Motions/<rig>/<clip>.asset. Returns the events and a PNG with the tip path and event labels. --clip takes an FBX, an .anim or a folder.",
            Effect = CommandEffect.Additive)]
        internal static ExitCode Motion(CommandContext cmd,
            [CliArg("rig", "Rig file name without .json", Required = true)] string rig = "",
            [CliArg("clip", "Animation FBX/.anim asset path, or a folder of them", Required = true)] string clip = "") =>
            Out(cmd, Forge.Motion(rig, clip));

        [CliGroupCommand(Group, "List the animation clips in a folder (or one FBX) with their events for a rig: kind, time and contact time per event, and clip length. Only clips with no record or a stale one are baked (rig, clip or Motions/<rig>/_events.json changed). Writes Assets/VfxForge/Motions/<rig>/_list.json. Use it to pick moves from a bought animation package; add hand-timed events (release, cast…) to _events.json as {\"<clip>#<seconds>\": \"<event>\"}.",
            Name = "motion-list", Effect = CommandEffect.Additive)]
        internal static ExitCode MotionList(CommandContext cmd,
            [CliArg("rig", "Rig file name without .json", Required = true)] string rig = "",
            [CliArg("folder", "Folder of animation FBX/.anim, or one asset path", Required = true)] string folder = "") =>
            Out(cmd, Forge.MotionList(rig, folder));

        [CliGroupCommand(Group, "For a scene script, put each of its clips on actor 0 and report where the body root is at start, middle and end plus the root-motion path end, final facing and turn range. Use it to place the foe before rendering (whiff, snap).",
            Name = "roots", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Roots(CommandContext cmd,
            [CliArg("file", "Scene script JSON path", Required = true)] string file = "") =>
            Out(cmd, Forge.Roots(file));

        [CliGroupCommand(Group, "Play one animation (or every animation in a folder) on a rig, spawn the set's effects on its events (swing, thrust, hit, plant, dash, spin, land, charge) and render a contact sheet, an mp4 with synthesized sound and measurements (blade tip to band edge offset in m and px, sweep lag, blow-out/crush ratio, layers, particles, draw calls). Comma-separated --look/--set values (up to 4 combinations) render side by side. About 5-10 s per clip: pass --timeout for folders.",
            Effect = CommandEffect.Additive)]
        internal static ExitCode Bind(CommandContext cmd,
            [CliArg("rig", "Rig file name without .json", Required = true)] string rig = "",
            [CliArg("clip", "Animation FBX/.anim path, or a folder of them", Required = true)] string clip = "",
            [CliArg("set", "Set name(s), comma separated", Required = true)] string set = "",
            [CliArg("look", "Look name(s), comma separated (default: the set's look)")] string look = "",
            [CliArg("stage", "Stage file name (Assets/VfxForge/Stages/<name>.json): clip windows, repeats, body moves")] string stage = "",
            [CliArg("camera", "Preview camera preset (default: side 45 degrees fitted to the body)")] string camera = "",
            [CliArg("out", "Output folder (default Logs/VfxForge/bind_<rig>/<stamp>)")] string outDir = "") =>
            Out(cmd, Forge.Bind(rig, clip, set, look, stage, camera, outDir));

        [CliGroupCommand(Group, "Record a style: copy a set, its look and every recipe it uses to Styles/<name>/ and write style.json (layer make-up per event kind, appear/hold/fade ratios, core/body/rim brightness and hue gaps, saturation, intensities, your note). Later edits to the originals do not change the record.",
            Name = "style-save", Effect = CommandEffect.Additive)]
        internal static ExitCode StyleSave(CommandContext cmd,
            [CliArg("name", "Style name", Required = true)] string name = "",
            [CliArg("set", "Set name", Required = true)] string set = "",
            [CliArg("look", "Look name (default: the set's look)")] string look = "",
            [CliArg("note", "What the user called this result, where it came from")] string note = "") =>
            Out(cmd, Forge.StyleSave(name, set, look, note));

        [CliGroupCommand(Group, "List recorded styles with their summaries. Read this to pick one when asked for 'that feel from before'.",
            Name = "style-list", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode StyleList(CommandContext cmd) => Out(cmd, Forge.StyleList());

        [CliGroupCommand(Group, "Unpack a recorded style as a new set, look and recipes (Sets/<as>.json, Looks/<as>.json, Recipes/<as>_<recipe>.json). --mix other:0.3 blends look colours/intensities and same-named layers' appear/peak/sustain/fade 30% toward another style; layer make-up and blend mode stay the first style's. Refuses to overwrite existing files.",
            Name = "style-use", Effect = CommandEffect.Additive)]
        internal static ExitCode StyleUse(CommandContext cmd,
            [CliArg("name", "Recorded style name", Required = true)] string name = "",
            [CliArg("as", "New name for the set, look and recipe prefix", Required = true)] string asName = "",
            [CliArg("mix", "Blend with another style: <style>:<0-1>")] string mix = "") =>
            Out(cmd, Forge.StyleUse(name, asName, mix));

        [CliGroupCommand(Group, "Render a fight script (JSON: actors with rig or model, clip tracks, moves, fx, hitstop, shake, camera keys). Writes a contact sheet every --step seconds and/or every frame (60 fps) as PNG into --out. Returns paths, frame counts, sound cues and warnings.",
            Effect = CommandEffect.Additive)]
        internal static ExitCode Seq(CommandContext cmd,
            [CliArg("file", "Script JSON path (project relative or absolute)", Required = true)] string file = "",
            [CliArg("from", "First scene second to output")] float from = 0f,
            [CliArg("to", "Last scene second (default: script length)")] float to = -1f,
            [CliArg("out", "Folder for every frame as PNG")] string outDir = "",
            [CliArg("sheet", "Contact sheet PNG path (default Logs/VfxForge/seq_<name>/<stamp>.png when --out is not given)")] string sheet = "",
            [CliArg("step", "Seconds between contact sheet cells")] float step = 0.1f,
            [CliArg("video", "MP4 path: encode every frame with synthesized sound (frames go to --out, or <video>_frames beside it)")] string video = "",
            [CliArg("wall", "Interpret [from, to) in video seconds, including hit stops.")] bool wall = false,
            [CliArg("solo", "Show only these FX groups, names or renderer nodes. Commas and trailing * allowed.")] string solo = "",
            [CliArg("hide", "Hide these FX groups, names or renderer nodes for preview only.")] string hide = "") =>
            Out(cmd, Forge.Seq(file, from, to, outDir, sheet, step, video, wall, solo, hide));

        [CliGroupCommand(Group, "Bake the chosen recipe into the profile's output folder (the prefab the game uses). Refuses while the recipe still has variants. With --all, bakes every recipe in the folder: checks all first and returns every problem at once.",
            Effect = CommandEffect.Idempotent)]
        internal static ExitCode Build(CommandContext cmd,
            [CliArg("name", "Recipe file name without .json")] string name = "",
            [CliArg("all", "Bake every recipe in the folder")] bool all = false,
            [CliArg("recipes", "With --all: recipe folder (default: profile's)")] string recipes = "",
            [CliArg("output", "With --all: output folder under Assets/ (default: profile's)")] string output = "",
            [CliArg("prefix", "With --all: prefab name prefix (default: profile's)")] string prefix = "") =>
            Out(cmd, all ? Forge.BuildAll(recipes, output, prefix) : Forge.Build(name));

        [CliGroupCommand(Group, "Check recipes without baking: unknown keys, kinds, params, colours, materials, anchors. Without --name checks every recipe. With --set, checks the set and runs the pro rules on each recipe it uses, per event kind and the look's style (slash needs 3+ arc layers with sweep, appear <= 0.1 s and fade >= 3x appear, light: only the smallest layers brighter than 1, ink: only the smallest layers darkest).",
            Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Check(CommandContext cmd,
            [CliArg("name", "Recipe file name without .json (default: all)")] string name = "",
            [CliArg("set", "Set name: check it and its recipes with the pro rules")] string set = "",
            [CliArg("look", "Look name: with --set overrides the set's look; with --name resolves slot colours (core, rim …)")] string look = "") =>
            Out(cmd, Forge.Check(name, set, look));

        [CliGroupCommand(Group, "Layer kinds, recipes, materials, palette, cameras and folders of this project's profile.",
            Effect = CommandEffect.ReadOnly)]
        internal static ExitCode List(CommandContext cmd) => Out(cmd, Forge.List());

        [CliGroupCommand(Group, "Preflight before a first run: checks the editor state, URP, package shaders, project files, ffmpeg and python, one line each with a fix. Run this first in a new project. --starter copies the smallest working kit (profile palette, a look, the archetypes, two recipes) without overwriting anything.",
            Effect = CommandEffect.Additive)]
        internal static ExitCode Doctor(CommandContext cmd,
            [CliArg("starter", "Copy the starter kit into the project first (existing files are kept)")] bool starter = false) =>
            Out(cmd, VfxForge.Editor.Doctor.Run(starter));

        [CliGroupCommand(Group, "Params of a layer kind (name, type, default, meaning). Without --kind lists every kind.",
            Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Layer(CommandContext cmd,
            [CliArg("kind", "Layer kind id, e.g. arc")] string kind = "") =>
            Out(cmd, Forge.Layer(kind));

        [CliGroupCommand(Group, "Compare two PNGs (e.g. a game capture and a preview): mean difference, 3x3 region differences, luma, and a side-by-side image.",
            Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Compare(CommandContext cmd,
            [CliArg("a", "First PNG (absolute or project relative)", Required = true)] string a = "",
            [CliArg("b", "Second PNG", Required = true)] string b = "") =>
            Out(cmd, Forge.Compare(a, b));

        [CliGroupCommand(Group, "Delete the work folder and generated textures that no prefab in the output folder uses.",
            Effect = CommandEffect.Additive)]
        internal static ExitCode Clean(CommandContext cmd) => Out(cmd, Forge.Clean());

        [CliGroupCommand(Group, "Make assets taken from a bought package (Tools~/assets/catalog.py take) usable here: materials on shaders URP cannot draw (Standard, Legacy, Mobile, old CG shaders, missing) become URP Lit or Particles/Unlit with their texture, colour and blend; models whose bones are a human skeleton become Humanoid; ogg/mp3 get a wav beside them. Then profiles the folder (see profile). Returns counts, one note per change and the profile file.",
            Name = "assets-fix", Effect = CommandEffect.Additive)]
        internal static ExitCode AssetsFix(CommandContext cmd,
            [CliArg("folder", "Folder under Assets, e.g. Assets/Bought/<package>", Required = true)] string folder = "") =>
            Out(cmd, Forge.AssetsFix(folder));

        [CliGroupCommand(Group, "Profile a folder with Unity: effect prefabs (size, length, looping, VFX Graph, colours), animation clips (length, loop, humanoid, root motion), sounds and textures. Writes Assets/VfxForge/Profiles/<folder>.json and returns one line per effect and clip. assets-fix runs this on its folder; build records baked prefabs in Profiles/_made.json. The Unity-free catalog is Tools~/assets/catalog.py.",
            Name = "profile", Effect = CommandEffect.Additive)]
        internal static ExitCode Profile(CommandContext cmd,
            [CliArg("folder", "Folder under Assets, e.g. Assets/Bought/<package>", Required = true)] string folder = "") =>
            Out(cmd, Forge.Profile(folder));

        [CliGroupCommand(Group, "Measure a bought prefab's own size as a scene script would show it at size 1 (particle scaling set to Hierarchy, simulated 0.2-2 s): width (larger of x/z) and height in metres, and its largest parts first. With --want <metres> also returns the size that gives that width. Use before placing a bought prefab: many are 10-20 m across and cover the camera.",
            Name = "prefab-size", Effect = CommandEffect.ReadOnly)]
        internal static ExitCode PrefabSize(CommandContext cmd,
            [CliArg("prefab", "Prefab path(s) under Assets, comma separated", Required = true)] string prefab = "",
            [CliArg("want", "Wanted width in metres (optional)")] float want = 0f) =>
            Out(cmd, Forge.PrefabSize(prefab, want));
    }
}
