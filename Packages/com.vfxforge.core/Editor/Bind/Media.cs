using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using VfxForge.Editor.Seq;

namespace VfxForge.Editor.Bind
{
    /// 장 PNG → mp4(ffmpeg), 소리 큐 → wav(Tools~/sfx.py).
    public static class Media
    {
        /// ffmpeg: 프로필 "ffmpeg" → 환경변수 VFXFORGE_FFMPEG → "ffmpeg"(PATH).
        public static string Ffmpeg(Profile p) =>
            !string.IsNullOrEmpty(p?.ffmpeg) ? p.ffmpeg
            : !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VFXFORGE_FFMPEG")) ? Environment.GetEnvironmentVariable("VFXFORGE_FFMPEG")
            : "ffmpeg";

        public static string Python(Profile p) => !string.IsNullOrEmpty(p?.python) ? p.python : "python";

        /// 패키지의 Tools~ 폴더.
        public static string ToolsDir()
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(Media).Assembly);
            return info != null ? Path.Combine(info.resolvedPath, "Tools~") : null;
        }

        /// frameDir/f0000.png… 를 fps로 이어 mp4. wav가 있으면 소리를 붙인다(짧은 쪽에 맞춤).
        public static string Encode(string frameDir,int fps,string wav,string mp4,Profile p=null)=>Encode(frameDir,fps,wav,mp4,p,0);
        // AAC and video encoders may buffer differently during a stream copy. Give both
        // paths the same exact audio sample count instead of ending on the next packet.
        static string PadToFrames(int count,int fps)
        {
            if(count<=0 || fps<=0)throw new ArgumentOutOfRangeException(nameof(count));
            long samples=(48000L*count+fps/2)/fps;
            return "aresample=48000,apad,atrim=end_sample="+samples.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        internal static string Encode(string frameDir,int fps,string wav,string mp4,Profile p,int frames)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(mp4)));
            var args = new List<string> { "-y", "-loglevel", "error", "-framerate", fps.ToString(), "-i", Path.Combine(frameDir, "f%04d.png") };
            bool sound = !string.IsNullOrEmpty(wav) && File.Exists(wav);
            if (sound) args.AddRange(new[] { "-i", wav });
            args.AddRange(new[] { "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "18", "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2" });
            if(sound)
            {
                args.AddRange(new[]{"-c:a","aac","-b:a","192k"});
                if(frames>0)args.AddRange(new[]{"-af",PadToFrames(frames,fps)});
                else args.Add("-shortest");
            }
            args.Add(mp4);
            Run(Ffmpeg(p), args, 300, "ffmpeg");
            return mp4;
        }

        public static List<string> SoundArgs(string script, string cueFile, string wav, string mapJson, float length, string soundsDir = null, string keysFile = null)
        {
            var args = new List<string> { script, "--cues", cueFile, "--out", wav };
            if (!string.IsNullOrEmpty(mapJson)) args.AddRange(new[] { "--map", mapJson });
            if (!string.IsNullOrEmpty(soundsDir)) args.AddRange(new[] { "--sounds", soundsDir });
            if (!string.IsNullOrEmpty(keysFile)) args.AddRange(new[] { "--keys", keysFile });
            // 소리 길이 = 영상 길이(ffmpeg -shortest가 영상 끝을 자르지 않게)
            if (length > 0f) args.AddRange(new[] { "--length", length.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) });
            return args;
        }

        /// 중간부터 찍은 영상용: from(첫 장 벽시간) 앞 큐는 버리고 나머지를 그만큼 당긴 새 목록.
        public static List<SeqCue> ShiftCues(IList<SeqCue> cues, float from, (int begin, int end)? frames = null) =>
            cues.Where(c => frames.HasValue ? Seq.Seq.InWindow(c.wall, frames.Value) : c.wall >= from - 1e-4f)
                .Select(c => { var d = c; d.wall = Math.Max(0f, c.wall - from); return d; }).ToList();

        /// sfx.py 큐 줄: 영상 길이 뒤 큐는 뺀다.
        public static List<object> CueRows(IList<SeqCue> cues, float length) => cues.Where(c => c.wall <= length + 1e-3f).Select(c =>
        {
            object row = new
            {
                t = Math.Round(c.wall, 4), kind = c.kind, recipe = c.recipe, sound = c.sound, strength = Math.Round(c.strength, 3),
                pitch = Math.Round(c.pitch, 3), gain = Math.Round(c.gain, 3), step = c.step, role = c.role, rate = Math.Round(c.rate, 4),
            };
            if (string.IsNullOrEmpty(c.cueId)) return row;
            var identified = Newtonsoft.Json.Linq.JObject.FromObject(row);
            identified["cueId"] = c.cueId;
            return identified;
        }).ToList();

        /// sfx.py 키 줄(덕킹·마무리 쉼·재기): 찍기 시작(from) 앞 키는 버리고 그만큼 당긴다.
        public static List<object> KeyRows(IList<SeqClock.Hold> keys, float from, (int begin, int end)? frames = null) => (keys ?? new List<SeqClock.Hold>())
            .Where(h => frames.HasValue ? Seq.Seq.InWindow(h.wall, frames.Value) : h.wall >= from - 1e-4f)
            .Select(h => (object)new { t = Math.Round(Math.Max(0f, h.wall - from), 4), role = h.role ?? "light" }).ToList();

        /// 큐(벽시간)를 sfx.py로 합성해 wav(+ 옆에 재기 <wav>.json·<wav>.png). mapJson: 종류·레시피 → 소리 이름 덮어쓰기(없으면 null).
        /// 소리 조립표는 프로필 sounds 폴더(Assets/VfxForge/Sounds)가 먼저, 없으면 패키지 Samples~/Sounds.
        public static string Sound(IList<SeqCue> cues, float length, string wav, string mapJson, Profile p = null, IList<object> keys = null)
        {
            var tools = ToolsDir() ?? throw new RecipeError("sound", "VfxForge 패키지 폴더를 못 찾았다(Tools~/sfx.py)");
            var script = Path.Combine(tools, "sfx.py");
            if (!File.Exists(script)) throw new RecipeError("sound", $"소리 스크립트가 없다: {script}");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(wav)));
            var cueFile = Path.ChangeExtension(wav, ".cues.json");
            File.WriteAllText(cueFile, JsonConvert.SerializeObject(CueRows(cues, length)));
            string keyFile = null;
            if (keys != null && keys.Count > 0)
            {
                keyFile = Path.ChangeExtension(wav, ".keys.json");
                File.WriteAllText(keyFile, JsonConvert.SerializeObject(keys));
            }
            var sounds = Path.Combine(Forge.ProjectRoot, (p ?? new Profile()).sounds ?? "Assets/VfxForge/Sounds");
            Run(Python(p), SoundArgs(script, cueFile, wav, mapJson, length, Directory.Exists(sounds) ? sounds : null, keyFile), 120, "python");
            return wav;
        }

        public static void Remix(string previous,string wav,string mp4,float duration,Profile p,int frames)
        {
            string script=Path.Combine(ToolsDir(),"sfx.py");
            string sounds=Path.Combine(Forge.ProjectRoot,p.sounds??"Assets/VfxForge/Sounds");
            var args=SoundArgs(script,Path.ChangeExtension(wav,".cues.json"),wav,null,duration,
                Directory.Exists(sounds)?sounds:null,Path.ChangeExtension(wav,".keys.json"));
            Run(Python(p),args,120,"python");
            Run(Ffmpeg(p),new[]{"-nostdin","-loglevel","error","-n","-i",previous,"-i",wav,
                "-map","0:v:0","-map","1:a:0","-c:v","copy","-c:a","aac","-b:a","192k","-af",PadToFrames(frames,60),"-movflags","+faststart",mp4},180,"ffmpeg");
        }

        static void Run(string exe, IList<string> args, int seconds, string what)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = string.Join(" ", args.Select(Quote)),
                UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true,
            };
            psi.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            Process proc;
            try { proc = Process.Start(psi); }
            catch (Exception e)
            {
                throw new RecipeError(what, $"{exe}를 못 띄웠다({e.Message}). 프로필 \"{what}\"에 경로를 적거나{(what == "ffmpeg" ? " 환경변수 VFXFORGE_FFMPEG를 둔다" : " PATH에 둔다")}");
            }
            using (proc)
            {
                var err = proc.StandardError.ReadToEndAsync();
                var outp = proc.StandardOutput.ReadToEndAsync();
                if (!proc.WaitForExit(seconds * 1000)) { try { proc.Kill(); } catch (Exception) { } throw new RecipeError(what, $"{seconds}초 안에 끝나지 않았다"); }
                if (proc.ExitCode != 0)
                {
                    var tail = (err.Result + outp.Result).Trim();
                    if (tail.Length > 600) tail = tail.Substring(tail.Length - 600);
                    throw new RecipeError(what, $"실패(코드 {proc.ExitCode}): {tail}");
                }
            }
        }

        static string Quote(string a) => a.Length > 0 && a.IndexOfAny(new[] { ' ', '"', '\t' }) < 0 ? a : "\"" + a.Replace("\"", "\\\"") + "\"";
    }
}
