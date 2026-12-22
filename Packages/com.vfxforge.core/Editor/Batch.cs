using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace VfxForge.Editor
{
    /// 켜 둔 에디터나 com.unity.pipeline 없이 명령줄에서 쓰는 입구.
    /// Unity -batchmode -projectPath <프로젝트> -executeMethod VfxForge.Editor.Batch.Run -vfx shot --file Assets/VfxForge/Scenes/a.json --video [--result out.json]
    /// 결과 JSON은 --result(기본 Logs/VfxForge/batch.json)에 쓰고, error가 있으면 코드 1로 끝난다. -quit은 붙이지 않는다(스스로 끝낸다).
    public static class Batch
    {
        public const string DefaultResult = "Logs/VfxForge/batch.json";
        const string Help = "doctor [--starter] | build --name X | build-all [--recipes 폴더] [--output 폴더] [--prefix X] | check [--name X] [--set X] [--look X] | list | layer [--kind X] | try --name X [--times 0,0.1] [--camera X] [--scenario X] | snap --name X [--times T] | measure --name X | seq --file scene.json [--from T] [--to T] [--clock scene|wall] [--out frames] [--sheet out.png] [--step T] [--video out.mp4] [--solo group[,group]] [--hide group[,group]] | seq-bench --file scene.json --from T | shot --file a.json[,b.json] [--video] [--full] | flow-library --out 폴더 [--full] | flow-exchange --file source.json --out folder [--solo water] | flow --file source.json --out folder [--shoot | --revisions [--clean]] [--full] | compose --file brief.json [--plan] [--pick id] [--shoot] [--video] [--full]";

        public static void Run()
        {
            int code = 1;
            try
            {
                var (o, path) = Execute(Environment.GetCommandLineArgs());
                File.WriteAllText(path, o.ToString(Formatting.Indented));
                var err = (string)o["error"];
                code = err == null ? 0 : 1;
                if (err != null) Debug.LogError("VfxForge: " + err);
                Debug.Log("VfxForge 결과: " + path);
            }
            catch (Exception e) { Debug.LogException(e); }
            if (Application.isBatchMode) EditorApplication.Exit(code);
        }

        /// 명령줄에서 -vfx 뒤를 읽어 부르고, 결과와 결과 파일 자리를 낸다.
        public static (JObject result, string path) Execute(string[] args)
        {
            string path = Path.Combine(Forge.ProjectRoot, DefaultResult);
            object r;
            try
            {
                var (cmd, opt) = Parse(args);
                if (opt.TryGetValue("result", out var rp)) path = Path.IsPathRooted(rp) ? rp : Path.Combine(Forge.ProjectRoot, rp);
                r = Call(cmd, opt);
            }
            catch (RecipeError e) { r = new { error = e.Message, path = e.Path }; }
            // 앞 실행의 성공 결과가 남아 읽히지 않게, 예상 밖 예외도 결과 파일에 error로 쓴다
            catch (Exception e) { Debug.LogException(e); r = new { error = $"{e.GetType().Name}: {e.Message}" }; }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            return (JObject.FromObject(r), path.Replace('\\', '/'));
        }

        static readonly Dictionary<string, string[]> Known = new Dictionary<string, string[]>
        {
            ["compose"] = new[] { "file", "pick", "plan", "shoot", "video", "full" },
            ["build"] = new[] { "name" }, ["build-all"] = new[] { "recipes", "output", "prefix" },
            ["check"] = new[] { "name", "set", "look" }, ["list"] = new string[0], ["layer"] = new[] { "kind" }, ["doctor"] = new[] { "starter" },
            ["flow-library"] = new[] { "out", "full" },
            ["flow-exchange"] = new[] { "file", "out", "solo" },
            ["flow"] = new[] { "file", "out", "shoot", "full", "revisions", "clean" },
            ["snap"] = new[] { "name", "times", "camera", "scenario", "variant", "look" },
            ["measure"] = new[] { "name", "scenario", "variant" },
            ["seq"] = new[] { "file", "from", "to", "clock", "out", "sheet", "step", "video", "solo", "hide" },
            ["seq-bench"] = new[] { "file", "from" },
            ["try"] = new[] { "name", "times", "camera", "scenario", "variant", "look" }, ["shot"] = new[] { "file", "video", "full" },
        };

        public static (string cmd, Dictionary<string, string> opt) Parse(string[] args)
        {
            int at = Array.IndexOf(args, "-vfx");
            if (at < 0 || at + 1 >= args.Length) throw new RecipeError("-vfx", "할 일을 적는다: " + Help);
            string cmd = args[at + 1];
            if (!Known.TryGetValue(cmd, out var keys)) throw new RecipeError("-vfx", $"'{cmd}'은 모르는 명령. {Help}");
            var opt = new Dictionary<string, string>();
            for (int i = at + 2; i < args.Length; i++)
            {
                // "--"로 시작하지 않으면 유니티 것이다(예: -logFile). 거기서 멈춘다.
                if (!args[i].StartsWith("--")) break;
                string k = args[i].Substring(2);
                if (k != "result" && Array.IndexOf(keys, k) < 0) throw new RecipeError("--" + k, $"'{cmd}'에 없는 값({(keys.Length > 0 ? string.Join(", ", keys) : "없음")}, result)");
                if ((k == "video" && cmd != "seq") || k == "full" || k == "plan" || k == "shoot" || k == "revisions" || k == "clean" || k == "starter") { opt[k] = "true"; continue; }
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--")) throw new RecipeError("--" + k, "값이 없다");
                opt[k] = args[++i];
            }
            return (cmd, opt);
        }

        static object Call(string cmd, Dictionary<string, string> o)
        {
            string V(string k) => o.TryGetValue(k, out var v) ? v : null;
            string Need(string k) => V(k) ?? throw new RecipeError("--" + k, "필요하다");
            float Seconds(string k, float fallback)
            {
                var value = V(k);
                if (value == null) return fallback;
                if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float t) ||
                    float.IsNaN(t) || float.IsInfinity(t) || t < 0f || (k == "step" && t <= 0f))
                    throw new RecipeError("--" + k, "초 단위의 유효한 값이 필요하다");
                return t;
            }
            if ((cmd == "flow-exchange" || cmd == "flow" || cmd == "try" || cmd == "snap" || cmd == "seq" || cmd == "seq-bench" || cmd == "shot" || cmd == "compose" && (V("shoot") != null || V("video") != null)) && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                throw new RecipeError("-nographics", "그림을 찍으려면 -nographics를 빼고 부른다(-batchmode는 그대로)");
            switch (cmd)
            {
                case "compose": return Forge.Compose(Need("file"), V("pick"), V("plan")!=null, V("shoot")!=null, V("video")!=null, V("full")!=null);
                case "flow-library": { var dst=Need("out"); bool all=V("full")!=null; return Forge.Safe(() => new { entries=FlowLibrary.List(dst,all) }); }
                case "flow-exchange": { var src=Need("file"); var dst=Need("out"); bool water=V("solo")=="water"; return Forge.Safe(() => FlowExchange.Run(src,dst,water)); }
                case "flow": { var src=Need("file"); var dst=Need("out"); bool shoot=V("shoot")!=null, all=V("full")!=null, revs=V("revisions")!=null, fresh=V("clean")!=null; return Forge.Safe(() => FlowBuild.Run(src,dst,shoot,all,revs,fresh)); }
                case "build": return Forge.Build(Need("name"));
                case "build-all": return Forge.BuildAll(V("recipes"), V("output"), V("prefix"));
                case "check": return Forge.Check(V("name"), V("set"), V("look"));
                case "list": return Forge.List();
                case "layer": return Forge.Layer(V("kind"));
                case "doctor": return Doctor.Run(V("starter") != null);
                case "snap": return Forge.Snap(Need("name"), V("times"), V("camera"), V("scenario"), V("variant"), V("look"));
                case "measure": return Forge.Measure(Need("name"), V("scenario"), V("variant"));
                case "seq-bench": return Forge.SeqBench(Need("file"), Seconds("from", 0f));
                case "seq":
                {
                    string clock = V("clock") ?? "scene";
                    if (clock != "wall" && clock != "scene") throw new RecipeError("--clock", "scene 또는 wall");
                    float from = Seconds("from", 0f), to = Seconds("to", -1f);
                    if (to >= 0f && (to < from || (clock == "wall" && to == from)))
                        throw new RecipeError("--to", "끝 시각이 시작 시각보다 뒤여야 한다");
                    return Forge.Seq(Need("file"), from, to, V("out"), V("sheet"), Seconds("step", .1f), V("video"),
                        clock == "wall", V("solo"), V("hide"));
                }
                case "try": return Forge.Try(Need("name"), V("times"), V("camera"), V("scenario"), V("variant"), V("look"));
                default: return Forge.Shot(Need("file"), V("video") != null, V("full") != null);
            }
        }
    }
}
