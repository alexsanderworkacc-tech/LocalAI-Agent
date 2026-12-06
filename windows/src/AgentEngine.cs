using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LocalAI
{
    public class ModelEntry
    {
        public string Name;
        public string File;
        public string Path;
        public double Gb;
        public bool HasVision;
        public bool Active;
    }

    public class ProjectEntry
    {
        public string name;
        public string path;
    }

    public class HealthState
    {
        public bool Ready;
        public bool Loading;
        public bool Vision;
        public string Error = "";
        public string Phase = "";
    }

    public class SysStats
    {
        public string VramText = "";
        public bool BlenderRunning;
        public string GpuName = "GPU";
        public int GpuUtilPct;
        public double VramUsedGb;
        public double VramTotalGb;
        public double PowerDrawW;
        public double PowerLimitW;
        public int GpuTempC;
        public string CpuName = "CPU";
        public int CpuUtilPct;
        public double RamUsedGb;
        public double RamTotalGb;
        public List<string> Logs = new List<string>();
    }

    public class StreamResult
    {
        public string Content = "";
        public string Reasoning = "";
        public List<Dictionary<string, object>> ToolCalls = new List<Dictionary<string, object>>();
        public int PromptTokens;
        public double PromptMs;
        public double PromptTps;
        public double TtftMs;
        public int GenTokens;
        public double GenMs;
        public double GenTps;
        public bool Aborted;
        public string Error = "";
        public string Phase = "";
    }

    public class AgentEngine
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto, SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

        private readonly NativeLlamaRunner _runner = new NativeLlamaRunner();
        private readonly object _fileLock = new object();
        private SysStats _lastSysCache = new SysStats();
        private DateTime _lastGpuTime = DateTime.MinValue;
        private long _prevIdle = 0, _prevKernel = 0, _prevUser = 0;
        private string _cpuNameCache = "";

        public string GetSystemPrompt(ProjectEntry activeProject)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Ты локальный ИИ-агент на Windows ПК с инструментами управления системой, файлами, окнами, компьютерным зрением и мышью/клавиатурой.");
            sb.AppendLine("CRITICAL REQUIREMENT — LANGUAGE OF THOUGHTS (<think> / reasoning):");
            sb.AppendLine("1. ALWAYS write ALL of your internal reasoning / thoughts (<think> / reasoning_content) STRICTLY IN RUSSIAN LANGUAGE! Do NOT think in English at all. Example: \"Итак, пользователь спрашивает... Мне нужно...\". Always write the final answer in Russian too.");
            sb.AppendLine("2. ВИДИМОСТЬ ПРИЛОЖЕНИЙ НА РАБОЧЕМ СТОЛЕ: Когда пользователь просит открыть или запустить программу (Blender, Блокнот, браузер, .html файл, папку, документ и т.д.), ВСЕГДА используй инструмент open_app (он открывает окно прямо на главном рабочем столе поверх всех окон). Не запускай графические программы молча в скрытой консоли через run_command. Для фонового CLI-рендера Blender без окна используй run_command с флагом blender -b ... только когда окно не нужно.");
            sb.AppendLine("3. COMPUTER VISION И COMPUTER USE:");
            sb.AppendLine("   - Чтобы увидеть экран, открытые окна и точные координаты кнопок (cx, cy), вызови screen_capture().");
            sb.AppendLine("   - Для кликов, перетаскивания, скролла, ввода русского/английского текста и горячих клавиш используй desktop_action(action, ...), подставляя реальные экранные координаты.");
            sb.Append("4. Отвечай кратко, по делу и проверяй результат своих действий. В <think> рассуждай коротко и строго по текущему запросу, не придумывая лишних веток или несуществующего контекста.");
            string customSys = (Paths.CurrentConfig != null && !string.IsNullOrWhiteSpace(Paths.CurrentConfig.customSystemPrompt))
                ? Paths.CurrentConfig.customSystemPrompt.Trim()
                : "";
            if (!string.IsNullOrEmpty(customSys))
            {
                sb.Append("\n\nДОПОЛНИТЕЛЬНЫЕ ИНСТРУКЦИИ ПОЛЬЗОВАТЕЛЯ:\n");
                sb.Append(customSys);
            }
            if (activeProject != null && !string.IsNullOrEmpty(activeProject.path))
            {
                sb.AppendFormat("\n\nАКТИВНЫЙ ПРОЕКТ: \"{0}\".\nРабочая папка: {1}\nЧитай и создавай файлы проекта относительно этой папки.",
                    activeProject.name, activeProject.path);
            }
            return sb.ToString();
        }

        public void EnsureLlamaStartedAsync()
        {
            Task.Run(delegate()
            {
                try
                {
                    if (_runner.IsLoaded || _runner.IsLoading) return;
                    // Free any stale external llama-server process from old runs
                    string defModel = Paths.PickDefaultModel();
                    if (!string.IsNullOrEmpty(defModel))
                    {
                        _runner.LoadModel(defModel, Paths.CurrentConfig.perfMode, Paths.CurrentConfig.visionEnabled);
                    }
                }
                catch { }
            });
        }

        public string StartLlama(string modelPath, string perfMode, bool visionEnabled)
        {
            return _runner.LoadModel(modelPath, perfMode, visionEnabled);
        }

        public void StopLlama()
        {
            McpManager.DisconnectAll();
            _runner.Unload();
        }

        public void ResetEngineMemory()
        {
            _runner.ResetMemory();
        }

        public HealthState CheckHealth()
        {
            return new HealthState
            {
                Ready = _runner.IsLoaded,
                Loading = _runner.IsLoading,
                Vision = _runner.VisionReady,
                Error = _runner.LastError
            };
        }

        public string GetActiveLlamaModelPath()
        {
            if (!string.IsNullOrEmpty(_runner.ActiveModelPath)) return _runner.ActiveModelPath;
            return Paths.PickDefaultModel();
        }

        public List<ModelEntry> GetModels()
        {
            string activePath = GetActiveLlamaModelPath();
            var list = new List<ModelEntry>();
            foreach (string f in Paths.FindAllModelFiles())
            {
                var fi = new FileInfo(f);
                list.Add(new ModelEntry
                {
                    Name = Path.GetFileNameWithoutExtension(f),
                    File = fi.Name,
                    Path = f,
                    Gb = Math.Round(fi.Length / (1024.0 * 1024.0 * 1024.0), 2),
                    HasVision = !string.IsNullOrEmpty(Paths.FindMmprojForModel(f)),
                    Active = string.Equals(f, activePath, StringComparison.OrdinalIgnoreCase)
                });
            }
            return list;
        }

        public SysStats GetSysStats()
        {
            var res = new SysStats
            {
                VramText = _lastSysCache.VramText,
                GpuName = _lastSysCache.GpuName,
                GpuUtilPct = _lastSysCache.GpuUtilPct,
                VramUsedGb = _lastSysCache.VramUsedGb,
                VramTotalGb = _lastSysCache.VramTotalGb,
                PowerDrawW = _lastSysCache.PowerDrawW,
                PowerLimitW = _lastSysCache.PowerLimitW,
                GpuTempC = _lastSysCache.GpuTempC,
                CpuName = _lastSysCache.CpuName,
                CpuUtilPct = _lastSysCache.CpuUtilPct,
                RamUsedGb = _lastSysCache.RamUsedGb,
                RamTotalGb = _lastSysCache.RamTotalGb
            };
            res.BlenderRunning = Process.GetProcessesByName("blender").Length > 0;
            res.Logs = NativeLlamaRunner.GetRecentLogs(36);

            // Instant CPU name
            if (string.IsNullOrEmpty(_cpuNameCache))
            {
                try
                {
                    using (var rk = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                    {
                        if (rk != null)
                        {
                            string cn = (rk.GetValue("ProcessorNameString") ?? "").ToString().Trim();
                            if (!string.IsNullOrEmpty(cn)) _cpuNameCache = cn.Replace("(R)", "").Replace("(TM)", "").Replace("CPU", "").Trim();
                        }
                    }
                }
                catch { }
                if (string.IsNullOrEmpty(_cpuNameCache)) _cpuNameCache = "CPU";
            }
            res.CpuName = _cpuNameCache;

            // Instant RAM usage
            try
            {
                var ms = new MEMORYSTATUSEX();
                ms.dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref ms) && ms.ullTotalPhys > 0)
                {
                    double totGb = ms.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                    double usedGb = (ms.ullTotalPhys - ms.ullAvailPhys) / (1024.0 * 1024.0 * 1024.0);
                    res.RamTotalGb = Math.Round(totGb, 1);
                    res.RamUsedGb = Math.Round(usedGb, 1);
                }
            }
            catch { }

            // Instant CPU utilization
            try
            {
                long idle, kernel, user;
                if (GetSystemTimes(out idle, out kernel, out user))
                {
                    if (_prevKernel != 0 || _prevUser != 0)
                    {
                        long dIdle = idle - _prevIdle;
                        long dTotal = (kernel - _prevKernel) + (user - _prevUser);
                        if (dTotal > 0)
                        {
                            int pct = (int)Math.Round(100.0 * (dTotal - dIdle) / dTotal);
                            res.CpuUtilPct = Math.Max(0, Math.Min(100, pct));
                        }
                    }
                    _prevIdle = idle;
                    _prevKernel = kernel;
                    _prevUser = user;
                }
            }
            catch { }

            if ((DateTime.UtcNow - _lastGpuTime).TotalSeconds >= 2.0)
            {
                _lastGpuTime = DateTime.UtcNow;
                try
                {
                    var p = Process.Start(new ProcessStartInfo
                    {
                        FileName = "nvidia-smi",
                        Arguments = "--query-gpu=name,utilization.gpu,memory.used,memory.total,power.draw,power.limit,temperature.gpu --format=csv,noheader,nounits",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true
                    });
                    if (p != null)
                    {
                        string line = p.StandardOutput.ReadToEnd().Trim();
                        p.WaitForExit(900);
                        string[] parts = line.Split(',');
                        if (parts.Length >= 7)
                        {
                            var inv = System.Globalization.CultureInfo.InvariantCulture;
                            res.GpuName = parts[0].Trim().Replace("NVIDIA GeForce ", "");
                            int gUtil; int.TryParse(parts[1].Trim(), out gUtil); res.GpuUtilPct = gUtil;
                            double mUsed; double.TryParse(parts[2].Trim(), System.Globalization.NumberStyles.Float, inv, out mUsed);
                            double mTot; double.TryParse(parts[3].Trim(), System.Globalization.NumberStyles.Float, inv, out mTot);
                            res.VramUsedGb = Math.Round(mUsed / 1024.0, 1);
                            res.VramTotalGb = Math.Round(mTot / 1024.0, 1);
                            double pDraw; double.TryParse(parts[4].Trim(), System.Globalization.NumberStyles.Float, inv, out pDraw); res.PowerDrawW = Math.Round(pDraw, 0);
                            double pLim; double.TryParse(parts[5].Trim(), System.Globalization.NumberStyles.Float, inv, out pLim); res.PowerLimitW = Math.Round(pLim, 0);
                            int gTemp; int.TryParse(parts[6].Trim(), out gTemp); res.GpuTempC = gTemp;
                            res.VramText = string.Format("VRAM {0:0.0}/{1:0.0} ГБ • GPU {2}%", res.VramUsedGb, res.VramTotalGb, res.GpuUtilPct);
                        }
                    }
                }
                catch { }
            }
            _lastSysCache = res;
            return res;
        }

        // --- Persistence (#4 crash-safe) ---
        public List<ProjectEntry> LoadProjects()
        {
            lock (_fileLock)
            {
                try
                {
                    if (File.Exists(Paths.ProjectsFile))
                    {
                        string txt = File.ReadAllText(Paths.ProjectsFile, Encoding.UTF8);
                        return Paths.CreateSerializer().Deserialize<List<ProjectEntry>>(txt) ?? new List<ProjectEntry>();
                    }
                }
                catch { }
                return new List<ProjectEntry>();
            }
        }

        public void SaveProjects(List<ProjectEntry> list)
        {
            lock (_fileLock)
            {
                Paths.AtomicWriteText(Paths.ProjectsFile, Paths.CreateSerializer().Serialize(list));
            }
        }

        public List<string> ListChats()
        {
            var res = new List<string>();
            try
            {
                var files = new DirectoryInfo(Paths.ChatsDir).GetFiles("*.json");
                Array.Sort(files, delegate(FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
                foreach (var f in files) res.Add(f.Name);
            }
            catch { }
            return res;
        }

        public string GetLastChatFile()
        {
            string last = Paths.CurrentConfig.lastChatFile;
            if (!string.IsNullOrEmpty(last) && File.Exists(Path.Combine(Paths.ChatsDir, Path.GetFileName(last))))
                return last;
            var all = ListChats();
            return all.Count > 0 ? all[0] : "";
        }

        public List<Dictionary<string, object>> LoadChat(string file)
        {
            string fp = Path.Combine(Paths.ChatsDir, Path.GetFileName(file ?? ""));
            lock (_fileLock)
            {
                if (!File.Exists(fp)) return new List<Dictionary<string, object>>();
                var messages = Paths.CreateSerializer().Deserialize<List<Dictionary<string, object>>>(LocalSecurity.ReadProtected(fp));
                if (messages == null) throw new InvalidDataException("Содержимое чата не удалось прочитать.");
                return messages;
            }
        }

        public void SaveChatAtomic(string file, List<Dictionary<string, object>> messages)
        {
            if (string.IsNullOrEmpty(file) || messages == null) return;
            string fname = Path.GetFileName(file);
            string fp = Path.Combine(Paths.ChatsDir, fname);
            string json = Paths.CreateSerializer().Serialize(messages);
            lock (_fileLock)
            {
                if (File.Exists(fp)) LocalSecurity.ReadProtected(fp);
                LocalSecurity.WriteProtected(fp, json);
            }
            if (Paths.CurrentConfig.lastChatFile != fname)
            {
                Paths.CurrentConfig.lastChatFile = fname;
                Paths.SaveConfig();
            }
        }

        public Dictionary<string, string> LoadChatTitles()
        {
            string tp = Path.Combine(Paths.BaseDir, "chat_titles.json");
            lock (_fileLock)
            {
                try
                {
                    if (File.Exists(tp))
                    {
                        string txt = LocalSecurity.ReadProtected(tp);
                        return Paths.CreateSerializer().Deserialize<Dictionary<string, string>>(txt) ?? new Dictionary<string, string>();
                    }
                }
                catch { }
                return new Dictionary<string, string>();
            }
        }

        public void SetChatTitle(string file, string title)
        {
            if (string.IsNullOrEmpty(file) || string.IsNullOrWhiteSpace(title)) return;
            string fname = Path.GetFileName(file);
            string tp = Path.Combine(Paths.BaseDir, "chat_titles.json");
            lock (_fileLock)
            {
                var map = File.Exists(tp)
                    ? Paths.CreateSerializer().Deserialize<Dictionary<string, string>>(LocalSecurity.ReadProtected(tp))
                    : new Dictionary<string, string>();
                if (map == null) throw new InvalidDataException("Не удалось прочитать названия чатов.");
                map[fname] = title.Trim();
                LocalSecurity.WriteProtected(tp, Paths.CreateSerializer().Serialize(map));
            }
        }

        public void DeleteChat(string file)
        {
            string fname = Path.GetFileName(file ?? "");
            string fp = Path.Combine(Paths.ChatsDir, fname);
            lock (_fileLock)
            {
                if (File.Exists(fp)) File.Delete(fp);
            }
            if (Paths.CurrentConfig.lastChatFile == fname)
            {
                Paths.CurrentConfig.lastChatFile = "";
                Paths.SaveConfig();
            }
        }

        // --- Tools Definition & Execution ---
        private List<object> GetToolDefinitions()
        {
            var list = new List<object>
            {
                MakeTool("run_command", "Execute a PowerShell CLI command on Windows (returns stdout/stderr, timeout 60s). Use open_app instead for opening GUI programs or files visibly.",
                    new Dictionary<string, object> {
                        { "command", new Dictionary<string, object> { { "type", "string" } } }
                    }, new string[] { "command" }),

                MakeTool("open_app", "Launch an application, file, folder, or URL visibly on the user's primary desktop and bring its window to foreground (e.g. 'blender', 'D:\\\\scene.blend', 'notepad', 'https://...').",
                    new Dictionary<string, object> {
                        { "target", new Dictionary<string, object> { { "type", "string" }, { "description", "Executable name (e.g. 'blender'), file path, folder path, or URL." } } },
                        { "args", new Dictionary<string, object> { { "type", "string" }, { "description", "Optional command-line arguments." } } }
                    }, new string[] { "target" }),

                MakeTool("read_file", "Read text contents of a file.",
                    new Dictionary<string, object> {
                        { "path", new Dictionary<string, object> { { "type", "string" } } }
                    }, new string[] { "path" }),

                MakeTool("write_file", "Create or overwrite a text file.",
                    new Dictionary<string, object> {
                        { "path", new Dictionary<string, object> { { "type", "string" } } },
                        { "content", new Dictionary<string, object> { { "type", "string" } } }
                    }, new string[] { "path", "content" }),

                MakeTool("list_dir", "List files and folders in a directory.",
                    new Dictionary<string, object> {
                        { "path", new Dictionary<string, object> { { "type", "string" } } }
                    }, new string[] { "path" }),

                MakeTool("screen_capture", "Capture a screenshot of the screen (Computer Vision) with coordinate rulers, cursor crosshair, open window list, and active UI element coordinates.",
                    new Dictionary<string, object> {
                        { "mode", new Dictionary<string, object> { { "type", "string" }, { "enum", new string[] { "primary", "active", "all" } } } }
                    }, new string[] { }),

                MakeTool("desktop_action", "Control mouse, keyboard, and windows (Computer Use) using exact pixel coordinates or UI text (click_text).",
                    new Dictionary<string, object> {
                        { "action", new Dictionary<string, object> { { "type", "string" }, { "enum", new string[] { "move", "click", "double_click", "triple_click", "right_click", "middle_click", "click_text", "drag", "right_drag", "middle_drag", "scroll", "type", "hotkey", "focus_window", "wait" } } } },
                        { "x", new Dictionary<string, object> { { "type", "integer" } } },
                        { "y", new Dictionary<string, object> { { "type", "integer" } } },
                        { "x2", new Dictionary<string, object> { { "type", "integer" } } },
                        { "y2", new Dictionary<string, object> { { "type", "integer" } } },
                        { "delta", new Dictionary<string, object> { { "type", "integer" } } },
                        { "text", new Dictionary<string, object> { { "type", "string" } } },
                        { "keys", new Dictionary<string, object> { { "type", "string" } } },
                        { "window", new Dictionary<string, object> { { "type", "string" } } },
                        { "enter", new Dictionary<string, object> { { "type", "boolean" } } }
                    }, new string[] { "action" })
            };
            foreach (var mcpTool in McpManager.GetAllToolDefinitions()) list.Add(mcpTool);
            return list;
        }

        private Dictionary<string, object> MakeTool(string name, string desc, Dictionary<string, object> props, string[] req)
        {
            return new Dictionary<string, object>
            {
                { "type", "function" },
                { "function", new Dictionary<string, object> {
                    { "name", name },
                    { "description", desc },
                    { "parameters", new Dictionary<string, object> {
                        { "type", "object" },
                        { "properties", props },
                        { "required", req }
                    } }
                } }
            };
        }

        public Dictionary<string, object> ExecuteTool(string name, Dictionary<string, object> args, string cwd,
            bool approved = false, string permissionMode = "review", string approvedOutsidePath = null, bool turboSession = false)
        {
            if (args == null) args = new Dictionary<string, object>();
            if (string.IsNullOrEmpty(cwd)) cwd = Paths.WorkspaceDir;
            if (!Directory.Exists(cwd))
                return new Dictionary<string, object> { { "output", "Папка проекта недоступна." } };
            bool allowedByTurbo = turboSession && LocalSecurity.IsTurboTool(name);
            if (LocalSecurity.IsFileTool(name))
            {
                try
                {
                    bool outside;
                    string path = LocalSecurity.InspectFilePath(cwd, GetStr(args, "path"), out outside);
                    if (outside && !allowedByTurbo && !(approved && string.Equals(approvedOutsidePath, path, StringComparison.OrdinalIgnoreCase)))
                        throw new UnauthorizedAccessException("Путь вне папки проекта требует отдельного разрешения.");
                    args = new Dictionary<string, object>(args);
                    args["path"] = path;
                }
                catch (Exception ex)
                {
                    return new Dictionary<string, object> { { "output", "Файловая операция отклонена: " + ex.Message } };
                }
            }
            if (!allowedByTurbo && LocalSecurity.NeedsApproval(permissionMode, name) && !approved)
                return new Dictionary<string, object> { { "output", "Действие требует подтверждения пользователя." } };
            NativeLlamaRunner.AppendLog("[tool] " + name);

            string outText = "";
            string imageDataUrl = "";
            Dictionary<string, object> diff = null;

            switch (name)
            {
                case "run_command":
                    outText = DesktopTools.RunCommandSafe(GetStr(args, "command"), cwd, 60);
                    break;
                case "open_app":
                    outText = DesktopTools.OpenAppVisibly(GetStr(args, "target"), GetStr(args, "args"), cwd);
                    break;
                case "read_file":
                {
                    string tp = GetStr(args, "path");
                    if (File.Exists(tp))
                    {
                        string content = File.ReadAllText(tp, Encoding.UTF8);
                        if (content.Length > 14000) content = content.Substring(0, 14000) + "\n...(truncated)";
                        outText = content;
                    }
                    else outText = "ERROR: File not found: " + tp;
                    break;
                }
                case "write_file":
                {
                    string tp = GetStr(args, "path");
                    string content = GetStr(args, "content");
                    int oldLines = File.Exists(tp) ? File.ReadAllLines(tp, Encoding.UTF8).Length : 0;
                    int newLines = content.Split('\n').Length;
                    Paths.AtomicWriteText(tp, content);
                    int add = Math.Max(0, newLines - oldLines);
                    int rem = Math.Max(0, oldLines - newLines);
                    if (oldLines > 0 && add == 0 && rem == 0) { add = newLines; rem = oldLines; }
                    outText = "OK: File written to " + tp;
                    diff = new Dictionary<string, object> { { "added", add }, { "removed", rem } };
                    break;
                }
                case "list_dir":
                {
                    string tp = GetStr(args, "path");
                    if (Directory.Exists(tp))
                    {
                        var sb = new StringBuilder();
                        foreach (var d in new DirectoryInfo(tp).GetDirectories())
                            sb.AppendFormat("[DIR]  {0}\n", d.Name);
                        foreach (var f in new DirectoryInfo(tp).GetFiles())
                            sb.AppendFormat("{0,10}  {1}\n", f.Length, f.Name);
                        outText = sb.ToString();
                    }
                    else outText = "ERROR: Directory not found: " + tp;
                    break;
                }
                case "screen_capture":
                {
                    var cap = DesktopTools.ScreenCapture(GetStr(args, "mode"), true, 1280);
                    outText = GetStr(cap, "output");
                    imageDataUrl = GetStr(cap, "imageDataUrl");
                    break;
                }
                case "desktop_action":
                    outText = DesktopTools.DesktopAction(args);
                    break;
                default:
                    if (name.StartsWith("mcp__", StringComparison.Ordinal))
                        outText = McpManager.CallTool(name, args);
                    else
                        outText = "ERROR: Unknown tool: " + name;
                    break;
            }

            if (string.IsNullOrWhiteSpace(outText)) outText = "(no output)";
            if (outText.Length > 12000) outText = outText.Substring(0, 12000) + "\n...(truncated)";

            var res = new Dictionary<string, object> { { "output", outText }, { "diff", diff } };
            if (!string.IsNullOrEmpty(imageDataUrl)) res["imageDataUrl"] = imageDataUrl;
            return res;
        }

        public List<Dictionary<string, object>> BuildCleanMessagesForApi(List<Dictionary<string, object>> messages, bool visionSupported)
        {
            int imgCount = 0;
            var rev = new List<Dictionary<string, object>>();
            for (int i = messages.Count - 1; i >= 0; i--)
            {
                var orig = messages[i];
                var clean = new Dictionary<string, object>();
                foreach (var kv in orig)
                {
                    if (kv.Key.StartsWith("_")) continue;
                    clean[kv.Key] = kv.Value;
                }
                if (clean.ContainsKey("content") && clean["content"] is System.Collections.IEnumerable && !(clean["content"] is string))
                {
                    var newParts = new List<object>();
                    foreach (var pObj in (System.Collections.IEnumerable)clean["content"])
                    {
                        var part = pObj as Dictionary<string, object>;
                        if (part != null && GetStr(part, "type") == "image_url")
                        {
                            if (visionSupported && imgCount < 1)
                            {
                                newParts.Add(part);
                                imgCount++;
                            }
                            else
                            {
                                newParts.Add(new Dictionary<string, object> { { "type", "text" }, { "text", "[Старый скриншот пропущен для экономии контекста]" } });
                            }
                        }
                        else if (part != null)
                        {
                            newParts.Add(part);
                        }
                    }
                    clean["content"] = newParts;
                }
                rev.Add(clean);
            }
            rev.Reverse();
            return rev;
        }

        public Task<StreamResult> StreamCompletionAsync(
            List<Dictionary<string, object>> cleanMessages,
            string effort,
            Action<string, string, StreamResult> onDelta,
            CancellationToken ct)
        {
            return Task.Run(delegate()
            {
                var res = new StreamResult();
                if (!_runner.IsLoaded)
                {
                    res.Error = _runner.IsLoading
                        ? "Модель ещё загружается в память, подождите немного."
                        : ("Модель не загружена. " + _runner.LastError);
                    return res;
                }

                float temp = 0.6f;
                if (effort == "low") temp = 0.3f;
                else if (effort == "xhigh") temp = 0.8f;
                if (Paths.CurrentConfig != null && Paths.CurrentConfig.temperature >= 0)
                    temp = (float)Paths.CurrentConfig.temperature;
                int maxTok = (Paths.CurrentConfig != null && Paths.CurrentConfig.maxTokens >= 64)
                    ? Paths.CurrentConfig.maxTokens
                    : 8192;

                bool thinkingOff = (effort == "off");
                List<byte[]> images;
                string prefillThink;
                string prompt = QwenTemplate.BuildPrompt(cleanMessages, GetToolDefinitions(), effort, _runner.VisionReady, out images, out prefillThink);

                var rawGen = new StringBuilder();
                long lastUiEmitMs = -100;
                int pTok, gTok;
                double pMs, gMs;
                bool aborted;
                string err;

                _runner.OnPhase = delegate(string phaseMsg)
                {
                    res.Phase = phaseMsg;
                    if (onDelta != null) onDelta("", "", res);
                };
                try
                {
                _runner.Generate(
                    prompt,
                    images,
                    temp,
                    maxTok,
                    delegate(string piece, int tokCount, double elapsedMs)
                    {
                        if (tokCount == 1 && res.TtftMs <= 0) res.TtftMs = elapsedMs;
                        rawGen.Append(piece);
                        if (elapsedMs - lastUiEmitMs >= 40.0 || tokCount == 1)
                        {
                            lastUiEmitMs = (long)elapsedMs;
                            string r, vis;
                            QwenTemplate.ParseStreaming(rawGen.ToString(), prefillThink, thinkingOff, out r, out vis);
                            res.Reasoning = r;
                            res.Content = vis;
                            res.GenTokens = tokCount;
                            res.GenMs = elapsedMs;
                            res.GenTps = tokCount / Math.Max(0.001, elapsedMs / 1000.0);
                            if (onDelta != null) onDelta(vis, r, res);
                        }
                    },
                    ct,
                    out pTok, out pMs, out gTok, out gMs, out aborted, out err);
                }
                finally
                {
                    _runner.OnPhase = null;
                }

                res.PromptTokens = pTok;
                res.PromptMs = pMs;
                res.PromptTps = pTok / Math.Max(0.001, pMs / 1000.0);
                res.GenTokens = gTok;
                res.GenMs = gMs;
                res.GenTps = gTok / Math.Max(0.001, gMs / 1000.0);
                res.Aborted = aborted;
                res.Error = err;

                string full = rawGen.ToString();
                string finalR, finalVis;
                QwenTemplate.ParseStreaming(full, prefillThink, thinkingOff, out finalR, out finalVis);
                res.Reasoning = finalR;
                res.Content = finalVis;
                if (!aborted && string.IsNullOrEmpty(err))
                {
                    res.ToolCalls = QwenTemplate.ParseFinalToolCalls(full, thinkingOff);
                }
                return res;
            });
        }

        public Task<string> CompactAsync(List<Dictionary<string, object>> cleanMessages)
        {
            return Task.Run(delegate()
            {
                var list = new List<Dictionary<string, object>>(cleanMessages);
                list.Add(new Dictionary<string, object>
                {
                    { "role", "user" },
                    { "content", "Подведи подробный итог всего нашего диалога на русском языке в формате Markdown: ключевые задачи, решения, пути к файлам и статус." }
                });
                List<byte[]> imgs;
                string pf;
                string prompt = QwenTemplate.BuildPrompt(list, null, "off", false, out imgs, out pf);
                var raw = new StringBuilder();
                int pt, gt; double pm, gm; bool ab; string er;
                _runner.Generate(prompt, null, 0.3f, 2048,
                    delegate(string piece, int tc, double em) { raw.Append(piece); },
                    CancellationToken.None, out pt, out pm, out gt, out gm, out ab, out er);
                string r, summary;
                QwenTemplate.ParseStreaming(raw.ToString(), "", true, out r, out summary);
                string sf = Path.Combine(Paths.SummariesDir, "summary_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".md");
                LocalSecurity.WriteProtected(sf, summary);
                return summary;
            });
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null) return v.ToString();
            return "";
        }
    }
}
