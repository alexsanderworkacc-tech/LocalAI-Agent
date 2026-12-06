using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace LocalAI
{
    public static class LocalSecurity
    {
        private const string DataHeader = "LocalAI-DPAPI-v1\n";

        public static string NormalizePermissions(string mode)
        {
            return mode == "auto" || mode == "default" ? "default" : "review";
        }

        public static bool NeedsApproval(string mode, string tool)
        {
            return NormalizePermissions(mode) == "review" || (tool != "read_file" && tool != "list_dir");
        }

        public static bool IsFileTool(string tool)
        {
            return tool == "read_file" || tool == "write_file" || tool == "list_dir";
        }

        private static bool IsUnder(string path, string folder)
        {
            string root = folder.TrimEnd(Path.DirectorySeparatorChar);
            return path.TrimEnd(Path.DirectorySeparatorChar).Equals(root, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsTurboTool(string tool)
        {
            return IsFileTool(tool) || tool == "run_command" || tool == "open_app" ||
                tool == "screen_capture" || tool == "desktop_action";
        }

        public static HttpWebResponse OpenHttpsDownload(Uri url, CancellationToken token)
        {
            for (int redirects = 0; redirects < 6; redirects++)
            {
                token.ThrowIfCancellationRequested();
                if (url.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(url.UserInfo))
                    throw new InvalidDataException("Перенаправление должно использовать HTTPS без встроенных учётных данных.");
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.AllowAutoRedirect = false;
                request.UserAgent = "LocalAI-Agent/1.0";
                request.Timeout = 30000;
                request.ReadWriteTimeout = 30000;
                HttpWebResponse response;
                using (token.Register(request.Abort))
                    response = (HttpWebResponse)request.GetResponse();
                int status = (int)response.StatusCode;
                if (status >= 200 && status < 300) return response;
                using (response)
                {
                    if (status < 300 || status >= 400 || string.IsNullOrWhiteSpace(response.Headers["Location"]))
                        throw new InvalidDataException("Некорректный ответ при загрузке модели.");
                    url = new Uri(url, response.Headers["Location"]);
                }
            }
            throw new InvalidDataException("Слишком много перенаправлений.");
        }

        public static string ReadProtected(string path, out bool legacy)
        {
            string value = File.ReadAllText(path, Encoding.UTF8);
            legacy = !value.StartsWith(DataHeader, StringComparison.Ordinal);
            if (legacy) return value;
            byte[] data = Convert.FromBase64String(value.Substring(DataHeader.Length));
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser));
        }

        public static void WriteProtected(string path, string value)
        {
            byte[] encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser);
            Paths.AtomicWriteText(path, DataHeader + Convert.ToBase64String(encrypted));
        }

        public static string ReadProtected(string path)
        {
            bool legacy;
            return ReadProtected(path, out legacy);
        }

        public static void ProtectLegacyFiles()
        {
            var files = new System.Collections.Generic.List<string>();
            files.AddRange(Directory.GetFiles(Paths.ChatsDir, "*.json"));
            files.AddRange(Directory.GetFiles(Paths.SummariesDir, "*.md"));
            files.Add(Path.Combine(Paths.BaseDir, "chat_titles.json"));
            files.Add(Path.Combine(Paths.BaseDir, "mcp_servers.json"));
            foreach (string file in files)
            {
                if (!File.Exists(file) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                bool alreadyProtected;
                using (var reader = new StreamReader(file, Encoding.UTF8, true))
                {
                    var prefix = new char[DataHeader.Length];
                    alreadyProtected = reader.ReadBlock(prefix, 0, prefix.Length) == prefix.Length &&
                        new string(prefix) == DataHeader;
                }
                if (!alreadyProtected) WriteProtected(file, File.ReadAllText(file, Encoding.UTF8));
            }
        }

        public static string InspectFilePath(string root, string requested, out bool outside)
        {
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            if (!Regex.IsMatch(fullRoot, @"^[A-Za-z]:($|\\)") || !Directory.Exists(root))
                throw new UnauthorizedAccessException("Выберите локальную папку проекта.");

            string path = Path.GetFullPath(Path.Combine(fullRoot + Path.DirectorySeparatorChar, requested ?? ""));
            if (!Regex.IsMatch(path, @"^[A-Za-z]:\\") ||
                (Path.IsPathRooted(requested ?? "") && !Regex.IsMatch(requested ?? "", @"^[A-Za-z]:[\\/]")))
                throw new UnauthorizedAccessException("Нужен обычный путь на локальном диске.");
            outside = !IsUnder(path, fullRoot);

            string relativeAppPath = path.StartsWith(Paths.BaseDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? path.Substring(Paths.BaseDir.Length + 1) : "";
            string topLevel = relativeAppPath.Split(Path.DirectorySeparatorChar)[0];
            if (Regex.IsMatch(topLevel, @"^(chats|summaries|llama-cpp|models|config\.json|mcp_servers\.json|chat_titles\.json|projects\.json|localai\.exe|.*\.log)$", RegexOptions.IgnoreCase))
                throw new UnauthorizedAccessException("Служебные данные приложения недоступны файловым инструментам.");

            string current = Path.GetPathRoot(path);
            foreach (string part in path.Substring(current.Length).Split(Path.DirectorySeparatorChar))
            {
                if (part.Length == 0) continue;
                if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal) ||
                    Regex.IsMatch(part, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])([.]|$)", RegexOptions.IgnoreCase))
                    throw new UnauthorizedAccessException("Недопустимый компонент пути.");
                current = Path.Combine(current, part);
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        throw new UnauthorizedAccessException("Файловый инструмент не следует по ссылкам и точкам подключения.");
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            return path;
        }

    }
}
