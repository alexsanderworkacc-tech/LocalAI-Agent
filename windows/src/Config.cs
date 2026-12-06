using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace LocalAI
{
    public class AppConfig
    {
        public string perfMode = "fast"; // fast | blender | cpu
        public string effort = "default";
        public string permMode = "review";
        public string lastChatFile = "";
        public string lastModelPath = "";
        public string activeProjectPath = "";
        public bool visionEnabled = true;

        // Context & Memory / VRAM
        public int contextSize = 0;         // 0 = auto (32768 fast, 16384 blender/cpu)
        public int gpuLayers = -1;          // -1 = auto, 0 = CPU only, 1..999
        public int moeGpuBlocks = -1;       // -1 = auto, 0 = all MoE on CPU, 1..64
        public int vramReserveMb = 1400;    // MB to keep free for OS/Blender/games
        public int nBatch = 0;              // 0 = auto (512 or 1024 by mode)
        public int nUbatch = 0;             // 0 = auto (128 or 256 by mode)
        public bool flashAttn = true;
        public string kvCacheType = "q8_0"; // f16 | q8_0 | q4_0
        public string offloadKqv = "auto";  // auto | on | off

        // CPU & Threads
        public int threadsGen = 0;          // 0 = auto
        public int threadsBatch = 0;        // 0 = auto

        // Sampling & Generation
        public double temperature = -1.0;   // < 0 = auto by effort (0.6 / 0.3 / 0.8)
        public int topK = 20;
        public double topP = 0.95;
        public double minP = 0.05;
        public double repeatPenalty = 1.03;
        public int repeatLastN = 64;
        public int maxTokens = 8192;
        public int seed = -1;               // -1 = random

        // Vision & Computer Use
        public int screenshotMaxWidth = 1024;
        public int screenshotQuality = 75;
        public string defaultMonitor = "primary"; // primary | secondary | all
        public bool failsafeEnabled = true;

        // System Prompt & UI
        public string customSystemPrompt = "";
        public bool minimizeToTrayOnClose = false;
        public bool globalHotkeyEnabled = true;
    }

    public static class Paths
    {
        public static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        public static readonly string ChatsDir = Path.Combine(BaseDir, "chats");
        public static readonly string SummariesDir = Path.Combine(BaseDir, "summaries");
        public static readonly string ModelsDir = Path.Combine(BaseDir, "models");
        public static readonly string WorkspaceDir = Path.Combine(BaseDir, "workspace");
        public static readonly string ProjectsFile = Path.Combine(BaseDir, "projects.json");
        public static readonly string ConfigFile = Path.Combine(BaseDir, "config.json");

        private static readonly object ConfigLock = new object();
        public static AppConfig CurrentConfig = new AppConfig();

        public static JavaScriptSerializer CreateSerializer()
        {
            var ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 64 * 1024 * 1024;
            ser.RecursionLimit = 100;
            return ser;
        }

        public static void EnsureInitialized()
        {
            Directory.CreateDirectory(ChatsDir);
            Directory.CreateDirectory(SummariesDir);
            Directory.CreateDirectory(ModelsDir);
            Directory.CreateDirectory(WorkspaceDir);

            LoadConfig();
        }

        public static void LoadConfig()
        {
            lock (ConfigLock)
            {
                try
                {
                    if (File.Exists(ConfigFile))
                    {
                        string txt = File.ReadAllText(ConfigFile, Encoding.UTF8);
                        var cfg = CreateSerializer().Deserialize<AppConfig>(txt);
                        if (cfg != null) CurrentConfig = cfg;
                    }
                }
                catch { }
            }
        }

        public static void SaveConfig()
        {
            lock (ConfigLock)
            {
                try
                {
                    string json = CreateSerializer().Serialize(CurrentConfig);
                    AtomicWriteText(ConfigFile, json);
                }
                catch { }
            }
        }

        public static void AtomicWriteText(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                    writer.Write(content);
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        public static string FindLlamaDir()
        {
            return Path.Combine(BaseDir, "llama-cpp");
        }

        public static List<string> GetModelDirectories()
        {
            var dirs = new List<string>();
            if (Directory.Exists(ModelsDir)) dirs.Add(ModelsDir);
            return dirs;
        }

        public static List<string> FindAllModelFiles()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            foreach (string d in GetModelDirectories())
            {
                try
                {
                    foreach (string f in Directory.GetFiles(d, "*.gguf", SearchOption.AllDirectories))
                    {
                        string name = Path.GetFileName(f);
                        if (name.StartsWith("mmproj", StringComparison.OrdinalIgnoreCase)) continue;
                        var split = Regex.Match(name, @"-(\d{5})-of-\d{5}\.gguf$", RegexOptions.IgnoreCase);
                        if (split.Success && split.Groups[1].Value != "00001") continue;
                        if (seen.Add(f)) result.Add(f);
                    }
                }
                catch { }
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public static string FindMmprojForModel(string modelPath)
        {
            var mmprojs = new List<string>();
            foreach (string d in GetModelDirectories())
            {
                try
                {
                    foreach (string f in Directory.GetFiles(d, "mmproj*.gguf", SearchOption.AllDirectories))
                        mmprojs.Add(f);
                }
                catch { }
            }
            if (mmprojs.Count == 0) return "";
            string mName = Path.GetFileNameWithoutExtension(modelPath).ToLowerInvariant();
            if (mName.Contains("heretic"))
            {
                foreach (string f in mmprojs)
                    if (Path.GetFileName(f).ToLowerInvariant().Contains("heretic")) return f;
            }
            if (mName.Contains("uncensored"))
            {
                foreach (string f in mmprojs)
                    if (Path.GetFileName(f).ToLowerInvariant().Contains("uncensored")) return f;
            }
            if (mName.Contains("qwen4"))
            {
                foreach (string f in mmprojs)
                    if (Path.GetFileName(f).ToLowerInvariant().Contains("qwen4")) return f;
            }
            return mmprojs[0];
        }

        public static string PickDefaultModel()
        {
            if (!string.IsNullOrEmpty(CurrentConfig.lastModelPath) && File.Exists(CurrentConfig.lastModelPath))
                return CurrentConfig.lastModelPath;
            string smallest = "";
            long size = long.MaxValue;
            foreach (string file in FindAllModelFiles())
            {
                var info = new FileInfo(file);
                if (!info.Exists || info.Length >= size) continue;
                smallest = file;
                size = info.Length;
            }
            return smallest;
        }

        public static string BuildLlamaArgs(string modelPath, string perfMode, bool useVision)
        {
            var sb = new StringBuilder();
            sb.AppendFormat("-m \"{0}\" --port 8080 -np 1", modelPath);

            if (useVision)
            {
                string mm = FindMmprojForModel(modelPath);
                if (!string.IsNullOrEmpty(mm) && File.Exists(mm))
                {
                    sb.AppendFormat(" -mm \"{0}\" --no-mmproj-offload", mm);
                }
            }

            if (string.Equals(perfMode, "blender", StringComparison.OrdinalIgnoreCase))
            {
                // Reserve ~3 GB VRAM & spare CPU cores so Blender Cycles/EEVEE doesn't stall
                sb.Append(" -t 4 -tb 6 -b 1024 -ub 512 -fit on -fitt 3072 -fa on -ctk q8_0 -ctv q8_0 -c 16384");
            }
            else if (string.Equals(perfMode, "cpu", StringComparison.OrdinalIgnoreCase))
            {
                // 0 VRAM mode: keep GPU 100% free for heavy Blender GPU rendering
                sb.Append(" -t 6 -tb 10 -ngl 0 -b 1024 -ub 512 -fa on -c 16384");
            }
            else
            {
                // Maximum LLM speed mode
                sb.Append(" -t 6 -tb 10 -b 2048 -ub 1024 -fit on -fitt 512 -fa on -ctk q8_0 -ctv q8_0 -c 32768");
            }
            return sb.ToString();
        }
    }
}
