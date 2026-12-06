using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LocalAI
{
    public class McpServerConfig
    {
        public string id = "";
        public string name = "";
        public string category = "Другое";
        public string description = "";
        public string transport = "stdio"; // stdio | http
        public string command = "";
        public string args = "";
        public string env = "";            // KEY=VALUE per line
        public string url = "";
        public string headers = "";        // Header: Value per line
        public bool enabled = false;
    }

    public class McpToolInfo
    {
        public string ServerId;
        public string ServerName;
        public string Name;
        public string FullName;
        public string Description;
        public Dictionary<string, object> InputSchema;
    }

    public class McpServerRuntime
    {
        public McpServerConfig Config;
        public Process Proc;
        public StreamWriter Stdin;
        public bool Connected;
        public string StatusText = "Отключён";
        public readonly object IoLock = new object();
        public int NextId = 1;
        public readonly Dictionary<int, ManualResetEventSlim> Waiters = new Dictionary<int, ManualResetEventSlim>();
        public readonly Dictionary<int, Dictionary<string, object>> Responses = new Dictionary<int, Dictionary<string, object>>();
        public List<McpToolInfo> Tools = new List<McpToolInfo>();
    }

    public static class McpManager
    {
        private static readonly object _lock = new object();
        private static readonly Dictionary<string, McpServerRuntime> _runtimes = new Dictionary<string, McpServerRuntime>(StringComparer.OrdinalIgnoreCase);
        private static List<McpServerConfig> _configs = new List<McpServerConfig>();
        private static bool _loaded = false;

        public static string McpConfigFile { get { return Path.Combine(Paths.BaseDir, "mcp_servers.json"); } }

        public static List<McpServerConfig> GetPresets()
        {
            return new List<McpServerConfig>
            {
                new McpServerConfig { id = "filesystem", name = "Filesystem", category = "Файлы и ОС", description = "Чтение, запись и поиск файлов в выбранной папке", transport = "stdio", command = "npx", args = "-y @modelcontextprotocol/server-filesystem \"" + Paths.BaseDir + "\"" },
                new McpServerConfig { id = "playwright", name = "Playwright Browser", category = "Браузер и Web", description = "Управление браузером, клики, формы и парсинг сайтов", transport = "stdio", command = "npx", args = "-y @playwright/mcp@latest" },
                new McpServerConfig { id = "fetch", name = "Web Fetch", category = "Браузер и Web", description = "Быстрая загрузка веб-страниц и конвертация в Markdown", transport = "stdio", command = "uvx", args = "mcp-server-fetch" },
                new McpServerConfig { id = "brave_search", name = "Brave Search", category = "Поиск", description = "Веб-поиск через Brave API (нужен BRAVE_API_KEY)", transport = "stdio", command = "npx", args = "-y @modelcontextprotocol/server-brave-search", env = "BRAVE_API_KEY=" },
                new McpServerConfig { id = "blender", name = "Blender MCP", category = "3D и Медиа", description = "Прямое управление сценами, объектами и рендером в Blender", transport = "stdio", command = "uvx", args = "blender-mcp" },
                new McpServerConfig { id = "github", name = "GitHub", category = "Разработка", description = "Репозитории, Issues, Pull Requests и код (нужен токен)", transport = "stdio", command = "npx", args = "-y @modelcontextprotocol/server-github", env = "GITHUB_PERSONAL_ACCESS_TOKEN=" },
                new McpServerConfig { id = "sqlite", name = "SQLite DB", category = "Базы данных", description = "SQL-запросы и анализ локальных баз данных .db", transport = "stdio", command = "uvx", args = "mcp-server-sqlite --db-path \"" + Path.Combine(Paths.BaseDir, "database.db") + "\"" },
                new McpServerConfig { id = "postgres", name = "PostgreSQL", category = "Базы данных", description = "Подключение к PostgreSQL (укажите строку подключения)", transport = "stdio", command = "npx", args = "-y @modelcontextprotocol/server-postgres postgresql://localhost/postgres" },
                new McpServerConfig { id = "docker", name = "Docker", category = "DevOps", description = "Контейнеры, образы, логи и docker-compose", transport = "stdio", command = "uvx", args = "mcp-server-docker" },
                new McpServerConfig { id = "memory", name = "Memory Graph", category = "Память и Логика", description = "Долговременный граф знаний между сессиями", transport = "stdio", command = "npx", args = "-y @modelcontextprotocol/server-memory" },
                new McpServerConfig { id = "sequential_thinking", name = "Sequential Thinking", category = "Память и Логика", description = "Структурированное пошаговое решение сложных задач", transport = "stdio", command = "npx", args = "-y @modelcontextprotocol/server-sequential-thinking" },
                new McpServerConfig { id = "notion", name = "Notion", category = "Продуктивность", description = "Чтение и создание страниц и баз в Notion", transport = "stdio", command = "npx", args = "-y @notionhq/notion-mcp-server", env = "OPENAPI_MCP_HEADERS={\"Authorization\":\"Bearer YOUR_TOKEN\",\"Notion-Version\":\"2022-06-28\"}" },
                new McpServerConfig { id = "slack", name = "Slack", category = "Коммуникации", description = "Сообщения и каналы в Slack", transport = "stdio", command = "npx", args = "-y @modelcontextprotocol/server-slack", env = "SLACK_BOT_TOKEN=\nSLACK_TEAM_ID=" }
            };
        }

        public static List<McpServerConfig> LoadConfigs()
        {
            lock (_lock)
            {
                if (_loaded) return new List<McpServerConfig>(_configs);
                _loaded = true;
                try
                {
                    if (File.Exists(McpConfigFile))
                    {
                        string json = LocalSecurity.ReadProtected(McpConfigFile);
                        var list = Paths.CreateSerializer().Deserialize<List<McpServerConfig>>(json);
                        if (list != null) _configs = list;
                    }
                }
                catch { }
                return new List<McpServerConfig>(_configs);
            }
        }

        public static void SaveConfigs(List<McpServerConfig> list)
        {
            lock (_lock)
            {
                if (File.Exists(McpConfigFile))
                {
                    var existing = Paths.CreateSerializer().Deserialize<List<McpServerConfig>>(LocalSecurity.ReadProtected(McpConfigFile));
                    if (existing == null) throw new InvalidDataException("Не удалось прочитать настройки MCP.");
                }
                var next = list ?? new List<McpServerConfig>();
                LocalSecurity.WriteProtected(McpConfigFile, Paths.CreateSerializer().Serialize(next));
                _configs = next;
                _loaded = true;
            }
        }

        public static string ConnectServer(McpServerConfig cfg)
        {
            if (cfg == null || string.IsNullOrWhiteSpace(cfg.id)) return "Некорректный ID сервера.";
            DisconnectServer(cfg.id);

            var rt = new McpServerRuntime { Config = cfg, StatusText = "Подключение..." };
            lock (_lock) { _runtimes[cfg.id] = rt; }

            try
            {
                if (string.Equals(cfg.transport, "http", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(cfg.url))
                    {
                        rt.StatusText = "Ошибка: пустой URL";
                        return rt.StatusText;
                    }
                    var initParams = new Dictionary<string, object>
                    {
                        { "protocolVersion", "2024-11-05" },
                        { "capabilities", new Dictionary<string, object>() },
                        { "clientInfo", new Dictionary<string, object> { { "name", "LocalAI-Agent" }, { "version", "1.0" } } }
                    };
                    SendHttpRpc(rt, "initialize", initParams);
                    var toolsResp = SendHttpRpc(rt, "tools/list", new Dictionary<string, object>());
                    ParseToolsList(rt, toolsResp);
                    rt.Connected = true;
                    rt.StatusText = string.Format("Подключён ({0} инстр.)", rt.Tools.Count);
                    NativeLlamaRunner.AppendLog(string.Format("[mcp] {0}: connected HTTP ({1} tools)", cfg.name, rt.Tools.Count));
                    return "";
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(cfg.command))
                    {
                        rt.StatusText = "Ошибка: не указана команда";
                        return rt.StatusText;
                    }

                    string fileName = cfg.command.Trim();
                    string arguments = cfg.args ?? "";
                    if (string.Equals(fileName, "npx", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(fileName, "npm", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(fileName, "uvx", StringComparison.OrdinalIgnoreCase))
                    {
                        arguments = "/c " + fileName + " " + arguments;
                        fileName = "cmd.exe";
                    }

                    var psi = new ProcessStartInfo
                    {
                        FileName = fileName,
                        Arguments = arguments,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardInput = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };

                    if (!string.IsNullOrWhiteSpace(cfg.env))
                    {
                        foreach (string rawLine in cfg.env.Replace("\r", "").Split('\n'))
                        {
                            int eq = rawLine.IndexOf('=');
                            if (eq > 0)
                            {
                                string k = rawLine.Substring(0, eq).Trim();
                                string v = rawLine.Substring(eq + 1).Trim();
                                if (!string.IsNullOrEmpty(k) && !string.IsNullOrEmpty(v))
                                    psi.EnvironmentVariables[k] = v;
                            }
                        }
                    }

                    var p = Process.Start(psi);
                    if (p == null)
                    {
                        rt.StatusText = "Не удалось запустить процесс";
                        return rt.StatusText;
                    }
                    rt.Proc = p;
                    rt.Stdin = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true };

                    // Background stdout reader
                    Task.Run(delegate() { ReadStdioLoop(rt); });
                    Task.Run(delegate()
                    {
                        try
                        {
                            while (!p.HasExited)
                            {
                                string errLine = p.StandardError.ReadLine();
                                if (errLine == null) break;
                                if (!string.IsNullOrWhiteSpace(errLine))
                                    NativeLlamaRunner.AppendLog("[mcp:" + cfg.id + "] " + errLine.Trim());
                            }
                        }
                        catch { }
                    });

                    var initParams = new Dictionary<string, object>
                    {
                        { "protocolVersion", "2024-11-05" },
                        { "capabilities", new Dictionary<string, object>() },
                        { "clientInfo", new Dictionary<string, object> { { "name", "LocalAI-Agent" }, { "version", "1.0" } } }
                    };
                    var initRes = SendStdioRpc(rt, "initialize", initParams, 15000);
                    if (initRes == null)
                    {
                        DisconnectServer(cfg.id);
                        rt.StatusText = "Таймаут initialize";
                        return rt.StatusText;
                    }
                    SendStdioNotification(rt, "notifications/initialized", new Dictionary<string, object>());

                    var toolsResp = SendStdioRpc(rt, "tools/list", new Dictionary<string, object>(), 12000);
                    if (toolsResp != null) ParseToolsList(rt, toolsResp);

                    rt.Connected = true;
                    rt.StatusText = string.Format("Подключён ({0} инстр.)", rt.Tools.Count);
                    NativeLlamaRunner.AppendLog(string.Format("[mcp] {0}: connected ({1} tools)", cfg.name, rt.Tools.Count));
                    return "";
                }
            }
            catch (Exception ex)
            {
                DisconnectServer(cfg.id);
                rt.StatusText = "Ошибка: " + ex.Message;
                return rt.StatusText;
            }
        }

        public static void DisconnectServer(string id)
        {
            McpServerRuntime rt = null;
            lock (_lock)
            {
                if (_runtimes.ContainsKey(id))
                {
                    rt = _runtimes[id];
                    _runtimes.Remove(id);
                }
            }
            if (rt != null)
            {
                rt.Connected = false;
                rt.StatusText = "Отключён";
                try { if (rt.Stdin != null) rt.Stdin.Close(); } catch { }
                try { if (rt.Proc != null && !rt.Proc.HasExited) DesktopTools.KillProcessTree(rt.Proc.Id); } catch { }
            }
        }

        public static void DisconnectAll()
        {
            List<string> ids;
            lock (_lock) { ids = new List<string>(_runtimes.Keys); }
            foreach (string id in ids) DisconnectServer(id);
        }

        public static McpServerRuntime GetRuntime(string id)
        {
            lock (_lock)
            {
                return _runtimes.ContainsKey(id) ? _runtimes[id] : null;
            }
        }

        public static List<Dictionary<string, object>> GetAllToolDefinitions()
        {
            var list = new List<Dictionary<string, object>>();
            lock (_lock)
            {
                foreach (var rt in _runtimes.Values)
                {
                    if (!rt.Connected) continue;
                    foreach (var t in rt.Tools)
                    {
                        var schema = t.InputSchema ?? new Dictionary<string, object> { { "type", "object" }, { "properties", new Dictionary<string, object>() } };
                        list.Add(new Dictionary<string, object>
                        {
                            { "type", "function" },
                            { "function", new Dictionary<string, object>
                                {
                                    { "name", t.FullName },
                                    { "description", string.Format("[MCP:{0}] {1}", t.ServerName, t.Description) },
                                    { "parameters", schema }
                                }
                            }
                        });
                    }
                }
            }
            return list;
        }

        public static string CallTool(string fullName, Dictionary<string, object> args)
        {
            McpServerRuntime targetRt = null;
            McpToolInfo targetTool = null;
            lock (_lock)
            {
                foreach (var rt in _runtimes.Values)
                {
                    if (!rt.Connected) continue;
                    foreach (var t in rt.Tools)
                    {
                        if (string.Equals(t.FullName, fullName, StringComparison.Ordinal))
                        {
                            targetRt = rt;
                            targetTool = t;
                            break;
                        }
                    }
                    if (targetTool != null) break;
                }
            }
            if (targetRt == null || targetTool == null)
                return "ERROR: MCP tool not found or server disconnected: " + fullName;

            var callParams = new Dictionary<string, object>
            {
                { "name", targetTool.Name },
                { "arguments", args ?? new Dictionary<string, object>() }
            };

            Dictionary<string, object> resp = string.Equals(targetRt.Config.transport, "http", StringComparison.OrdinalIgnoreCase)
                ? SendHttpRpc(targetRt, "tools/call", callParams)
                : SendStdioRpc(targetRt, "tools/call", callParams, 60000);

            if (resp == null) return "ERROR: MCP call timed out.";
            if (resp.ContainsKey("error") && resp["error"] != null)
                return "MCP ERROR: " + Paths.CreateSerializer().Serialize(resp["error"]);

            if (resp.ContainsKey("result") && resp["result"] is Dictionary<string, object>)
            {
                var r = (Dictionary<string, object>)resp["result"];
                if (r.ContainsKey("content") && r["content"] is System.Collections.IEnumerable)
                {
                    var sb = new StringBuilder();
                    foreach (object item in (System.Collections.IEnumerable)r["content"])
                    {
                        var d = item as Dictionary<string, object>;
                        if (d != null && d.ContainsKey("text") && d["text"] != null)
                            sb.AppendLine(d["text"].ToString());
                        else if (item != null)
                            sb.AppendLine(Paths.CreateSerializer().Serialize(item));
                    }
                    string s = sb.ToString().Trim();
                    return string.IsNullOrEmpty(s) ? "OK" : s;
                }
                return Paths.CreateSerializer().Serialize(r);
            }
            return Paths.CreateSerializer().Serialize(resp);
        }

        private static void ReadStdioLoop(McpServerRuntime rt)
        {
            try
            {
                while (rt.Proc != null && !rt.Proc.HasExited)
                {
                    string line = rt.Proc.StandardOutput.ReadLine();
                    if (line == null) break;
                    line = line.Trim();
                    if (string.IsNullOrEmpty(line) || !line.StartsWith("{")) continue;
                    try
                    {
                        var obj = Paths.CreateSerializer().Deserialize<Dictionary<string, object>>(line);
                        if (obj != null && obj.ContainsKey("id") && obj["id"] != null)
                        {
                            int id = Convert.ToInt32(obj["id"]);
                            lock (rt.IoLock)
                            {
                                rt.Responses[id] = obj;
                                if (rt.Waiters.ContainsKey(id)) rt.Waiters[id].Set();
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            rt.Connected = false;
        }

        private static Dictionary<string, object> SendStdioRpc(McpServerRuntime rt, string method, Dictionary<string, object> paramObj, int timeoutMs)
        {
            int id;
            var ev = new ManualResetEventSlim(false);
            lock (rt.IoLock)
            {
                id = rt.NextId++;
                rt.Waiters[id] = ev;
            }
            var req = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "method", method },
                { "params", paramObj ?? new Dictionary<string, object>() }
            };
            string json = Paths.CreateSerializer().Serialize(req);
            lock (rt.IoLock)
            {
                rt.Stdin.WriteLine(json);
                rt.Stdin.Flush();
            }
            bool ok = ev.Wait(timeoutMs);
            lock (rt.IoLock)
            {
                rt.Waiters.Remove(id);
                if (ok && rt.Responses.ContainsKey(id))
                {
                    var r = rt.Responses[id];
                    rt.Responses.Remove(id);
                    return r;
                }
            }
            return null;
        }

        private static void SendStdioNotification(McpServerRuntime rt, string method, Dictionary<string, object> paramObj)
        {
            var req = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "method", method },
                { "params", paramObj ?? new Dictionary<string, object>() }
            };
            string json = Paths.CreateSerializer().Serialize(req);
            lock (rt.IoLock)
            {
                rt.Stdin.WriteLine(json);
                rt.Stdin.Flush();
            }
        }

        private static Dictionary<string, object> SendHttpRpc(McpServerRuntime rt, string method, Dictionary<string, object> paramObj)
        {
            int id;
            lock (rt.IoLock) { id = rt.NextId++; }
            var reqObj = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "method", method },
                { "params", paramObj ?? new Dictionary<string, object>() }
            };
            byte[] body = Encoding.UTF8.GetBytes(Paths.CreateSerializer().Serialize(reqObj));
            Uri endpoint;
            if (!Uri.TryCreate(rt.Config.url.Trim(), UriKind.Absolute, out endpoint) ||
                (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)) ||
                !string.IsNullOrEmpty(endpoint.UserInfo))
                throw new InvalidOperationException("Для MCP требуется HTTPS. HTTP разрешён только на loopback.");
            var webReq = (HttpWebRequest)WebRequest.Create(endpoint);
            webReq.AllowAutoRedirect = false;
            if (endpoint.IsLoopback) webReq.Proxy = null;
            webReq.Method = "POST";
            webReq.ContentType = "application/json";
            webReq.Accept = "application/json";
            webReq.Timeout = 30000;
            if (!string.IsNullOrWhiteSpace(rt.Config.headers))
            {
                foreach (string hLine in rt.Config.headers.Replace("\r", "").Split('\n'))
                {
                    int col = hLine.IndexOf(':');
                    if (col > 0)
                    {
                        string hk = hLine.Substring(0, col).Trim();
                        string hv = hLine.Substring(col + 1).Trim();
                        if (!string.IsNullOrEmpty(hk)) webReq.Headers[hk] = hv;
                    }
                }
            }
            using (var rs = webReq.GetRequestStream()) rs.Write(body, 0, body.Length);
            using (var resp = (HttpWebResponse)webReq.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                if ((int)resp.StatusCode >= 300) throw new InvalidOperationException("MCP перенаправление отклонено.");
                string txt = sr.ReadToEnd();
                return Paths.CreateSerializer().Deserialize<Dictionary<string, object>>(txt);
            }
        }

        private static void ParseToolsList(McpServerRuntime rt, Dictionary<string, object> resp)
        {
            rt.Tools.Clear();
            if (resp == null || !resp.ContainsKey("result")) return;
            var res = resp["result"] as Dictionary<string, object>;
            if (res == null || !res.ContainsKey("tools")) return;
            var arr = res["tools"] as System.Collections.IEnumerable;
            if (arr == null) return;
            string safeSrv = rt.Config.id.Replace("-", "_").Replace(" ", "_");
            foreach (object item in arr)
            {
                var td = item as Dictionary<string, object>;
                if (td == null || !td.ContainsKey("name")) continue;
                string tname = td["name"].ToString();
                string desc = td.ContainsKey("description") && td["description"] != null ? td["description"].ToString() : "";
                var schema = td.ContainsKey("inputSchema") ? td["inputSchema"] as Dictionary<string, object> : null;
                rt.Tools.Add(new McpToolInfo
                {
                    ServerId = rt.Config.id,
                    ServerName = rt.Config.name,
                    Name = tname,
                    FullName = "mcp__" + safeSrv + "__" + tname,
                    Description = desc,
                    InputSchema = schema
                });
            }
        }
    }
}
