using System;
using System.IO;
using System.Text;

namespace WoollyDefense
{
    /// <summary>
    /// 저장 파일을 안전하게 쓰고 읽는다.
    /// 쓰기: 같은 폴더의 임시 파일(.tmp)에 끝까지 쓴 뒤 원본과 바꾸고, 바로 전 원본은 .bak 으로 남긴다 —
    /// 쓰는 도중 앱이 죽거나 저장 공간이 모자라도 원본이 반쯤 지워진 채로 남지 않는다.
    /// 읽기: 원본이 없거나 비었거나 읽을 수 없으면 .bak 을 읽는다.
    /// </summary>
    public static class SafeFile
    {
        public static string BackupPath(string path) => path + ".bak";
        static string TempPath(string path) => path + ".tmp";

        /// <summary>실패하면 예외를 던진다 (원본과 .bak 은 그대로 남는다).</summary>
        public static void WriteAtomic(string path, string text)
        {
            string tmp = TempPath(path);
            var bytes = new UTF8Encoding(false).GetBytes(text ?? "");
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
            if (!File.Exists(path))
            {
                File.Move(tmp, path);
                return;
            }
            try
            {
                File.Replace(tmp, path, BackupPath(path), true);
            }
            catch (Exception)
            {
                // File.Replace 를 못 쓰는 파일 시스템 — 원본을 .bak 으로 복사한 뒤 덮어쓴다
                File.Copy(path, BackupPath(path), true);
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
        }

        /// <summary>
        /// 원본 → .bak 순서로 읽어 parse 가 null 이 아닌 값을 돌려준 첫 파일을 쓴다. 둘 다 안 되면 null.
        /// fromBackup = .bak 에서 되살렸는지.
        /// </summary>
        public static T Read<T>(string path, Func<string, T> parse, out bool fromBackup, out string error) where T : class
        {
            fromBackup = false;
            error = null;
            foreach (var p in new[] { path, BackupPath(path) })
            {
                try
                {
                    if (!File.Exists(p)) continue;
                    string text = File.ReadAllText(p);
                    if (string.IsNullOrWhiteSpace(text)) { error = p + " 비어 있음"; continue; }
                    var v = parse(text);
                    if (v == null) { error = p + " 내용을 읽지 못함"; continue; }
                    fromBackup = p != path;
                    return v;
                }
                catch (Exception e) { error = p + ": " + e.Message; }
            }
            return null;
        }

        /// <summary>읽을 수 없는 저장 파일을 지우지 않고 옆에 보관한다 (나중에 되살려 볼 수 있게).</summary>
        public static void Quarantine(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                string dst = path + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                File.Move(path, dst);
            }
            catch (Exception) { /* 보관 실패는 무시 — 새로 시작하는 것이 우선 */ }
        }

        public static void DeleteWithBackup(string path)
        {
            foreach (var p in new[] { path, BackupPath(path), TempPath(path) })
                try { if (File.Exists(p)) File.Delete(p); } catch (Exception) { /* 무시 */ }
        }
    }
}
