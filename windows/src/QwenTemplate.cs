using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace LocalAI
{
    public static class QwenTemplate
    {
        public static string BuildPrompt(
            List<Dictionary<string, object>> messages,
            List<object> tools,
            string effort,
            bool visionEnabled,
            out List<byte[]> imagesOut,
            out string prefillThink)
        {
            imagesOut = new List<byte[]>();
            var ser = Paths.CreateSerializer();

            string eff = string.IsNullOrEmpty(effort) || effort == "default" ? "medium" : effort;
            bool thinkingOff = (eff == "off");

            // Merge leading system prompt into a single <|im_start|>system turn (Qwen3.5/Qwen4 standard)
            var sysParts = new List<string>();
            int startIdx = 0;
            while (startIdx < messages.Count)
            {
                string r0 = GetStr(messages[startIdx], "role");
                if (r0 == "system" || r0 == "developer")
                {
                    var sSb = new StringBuilder();
                    AppendContent(messages[startIdx].ContainsKey("content") ? messages[startIdx]["content"] : null, false, sSb, imagesOut);
                    string sTxt = sSb.ToString().Trim();
                    if (!string.IsNullOrEmpty(sTxt)) sysParts.Add(sTxt);
                    startIdx++;
                }
                else break;
            }

            var sb = new StringBuilder();
            sb.Append("<|im_start|>system\n");
            if (sysParts.Count > 0)
                sb.Append(string.Join("\n\n", sysParts.ToArray())).Append("\n\n");
            sb.Append("Reasoning effort is set to ").Append(eff).Append(".");
            if (tools != null && tools.Count > 0)
            {
                sb.Append("\n\n# Tools\n\nYou may call one or more functions to assist with the user query.\n\nYou are provided with function signatures within <tools></tools> XML tags:\n<tools>\n");
                foreach (var tool in tools)
                {
                    sb.Append(ser.Serialize(tool)).Append("\n");
                }
                sb.Append("</tools>\n\nIf you choose to call a function, use exactly this format:\n<tool_call>\n<function={function-name}>\n<parameter={parameter-name}>\n{parameter-value}\n</parameter>\n</function>\n</tool_call>");
            }
            sb.Append("<|im_end|>\n");

            for (int mi = startIdx; mi < messages.Count; mi++)
            {
                var msg = messages[mi];
                string role = GetStr(msg, "role");
                if (role == "developer") role = "system";

                if (role == "system" || role == "user")
                {
                    sb.Append("<|im_start|>").Append(role).Append("\n");
                    AppendContent(msg.ContainsKey("content") ? msg["content"] : null, visionEnabled, sb, imagesOut);
                    sb.Append("<|im_end|>\n");
                }
                else if (role == "assistant")
                {
                    string r = GetStr(msg, "reasoning_content");
                    if (string.IsNullOrEmpty(r)) r = GetStr(msg, "reasoning");
                    if (r == null) r = "";

                    var cSb = new StringBuilder();
                    AppendContent(msg.ContainsKey("content") ? msg["content"] : null, false, cSb, imagesOut);
                    string c = cSb.ToString();

                    sb.Append("<|im_start|>assistant\n<think>");
                    if (!thinkingOff || !string.IsNullOrEmpty(r))
                    {
                        sb.Append("\n").Append(r).Append("</think>");
                    }
                    else
                    {
                        sb.Append("</think>");
                    }
                    sb.Append(c);

                    if (msg.ContainsKey("tool_calls") && msg["tool_calls"] is IEnumerable)
                    {
                        foreach (var tcObj in (IEnumerable)msg["tool_calls"])
                        {
                            var tc = tcObj as Dictionary<string, object>;
                            if (tc == null) continue;
                            var fn = tc.ContainsKey("function") ? tc["function"] as Dictionary<string, object> : tc;
                            string fnName = GetStr(fn, "name");
                            string argsRaw = GetStr(fn, "arguments");
                            Dictionary<string, object> argsDict = null;
                            if (fn != null && fn.ContainsKey("arguments") && fn["arguments"] is Dictionary<string, object>)
                                argsDict = (Dictionary<string, object>)fn["arguments"];
                            else if (!string.IsNullOrWhiteSpace(argsRaw))
                            {
                                try { argsDict = ser.Deserialize<Dictionary<string, object>>(argsRaw); } catch { }
                            }

                            sb.Append("<tool_call>\n<function=").Append(fnName).Append(">\n");
                            if (argsDict != null)
                            {
                                foreach (var kv in argsDict)
                                {
                                    sb.Append("<parameter=").Append(kv.Key).Append(">\n");
                                    if (kv.Value is string) sb.Append((string)kv.Value);
                                    else if (kv.Value != null) sb.Append(ser.Serialize(kv.Value));
                                    sb.Append("\n</parameter>\n");
                                }
                            }
                            sb.Append("</function>\n</tool_call>");
                        }
                    }
                    sb.Append("<|im_end|>\n");
                }
                else if (role == "tool")
                {
                    sb.Append("<|im_start|>tool\n");
                    AppendContent(msg.ContainsKey("content") ? msg["content"] : null, visionEnabled, sb, imagesOut);
                    sb.Append("\n<|im_end|>\n");
                }
            }

            // Force Russian reasoning directly in assistant prefill tokens
            if (thinkingOff)
            {
                prefillThink = "";
                sb.Append("<|im_start|>assistant\n<think></think>");
            }
            else
            {
                prefillThink = "Итак, ";
                sb.Append("<|im_start|>assistant\n<think>\n").Append(prefillThink);
            }
            return sb.ToString();
        }

        private static void AppendContent(object contentObj, bool visionEnabled, StringBuilder sb, List<byte[]> imagesOut)
        {
            if (contentObj == null) return;
            if (contentObj is string)
            {
                sb.Append((string)contentObj);
                return;
            }
            if (contentObj is IEnumerable)
            {
                foreach (var itemObj in (IEnumerable)contentObj)
                {
                    if (itemObj is string) { sb.Append((string)itemObj); continue; }
                    var part = itemObj as Dictionary<string, object>;
                    if (part == null) continue;
                    string ptype = GetStr(part, "type");
                    if (ptype == "text")
                    {
                        sb.Append(GetStr(part, "text"));
                    }
                    else if ((ptype == "image_url" || ptype == "image") && visionEnabled)
                    {
                        string url = "";
                        if (part.ContainsKey("image_url") && part["image_url"] is Dictionary<string, object>)
                            url = GetStr((Dictionary<string, object>)part["image_url"], "url");
                        else
                            url = GetStr(part, "url");

                        byte[] raw = DecodeDataUrl(url);
                        if (raw != null && raw.Length > 0)
                        {
                            imagesOut.Add(raw);
                            sb.Append("<__media__>");
                        }
                    }
                }
            }
        }

        private static byte[] DecodeDataUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            int comma = url.IndexOf(',');
            if (comma < 0) return null;
            try { return Convert.FromBase64String(url.Substring(comma + 1)); }
            catch { return null; }
        }

        public static void ParseStreaming(
            string fullRaw,
            string prefillThink,
            bool thinkingOff,
            out string reasoning,
            out string visibleContent)
        {
            string s = fullRaw ?? "";
            if (thinkingOff)
            {
                reasoning = "";
                visibleContent = StripIncompleteAndToolCalls(s);
                return;
            }

            int endThink = s.IndexOf("</think>", StringComparison.Ordinal);
            if (endThink < 0)
            {
                reasoning = prefillThink + s;
                visibleContent = "";
                // Trim partial "</think" at tail so it doesn't flash inside reasoning box
                int tagHint = reasoning.LastIndexOf("</", StringComparison.Ordinal);
                if (tagHint >= 0 && tagHint >= reasoning.Length - 10)
                    reasoning = reasoning.Substring(0, tagHint);
            }
            else
            {
                reasoning = prefillThink + s.Substring(0, endThink);
                string after = s.Substring(endThink + 8);
                visibleContent = StripIncompleteAndToolCalls(after);
            }
        }

        private static string StripIncompleteAndToolCalls(string s)
        {
            // Remove complete <tool_call>...</tool_call>
            string clean = Regex.Replace(s, @"<tool_call>[\s\S]*?</tool_call>", "");
            // Hide incomplete trailing <tool_call...> while streaming
            int openTc = clean.IndexOf("<tool_call", StringComparison.Ordinal);
            if (openTc >= 0) clean = clean.Substring(0, openTc);
            else
            {
                int partial = clean.LastIndexOf('<');
                if (partial >= 0 && partial >= clean.Length - 12)
                {
                    string tail = clean.Substring(partial);
                    if ("<tool_call>".StartsWith(tail, StringComparison.Ordinal))
                        clean = clean.Substring(0, partial);
                }
            }
            return clean.TrimStart('\r', '\n');
        }

        public static List<Dictionary<string, object>> ParseFinalToolCalls(string fullRaw, bool thinkingOff)
        {
            var result = new List<Dictionary<string, object>>();
            string body = fullRaw ?? "";
            if (!thinkingOff)
            {
                int endThink = body.IndexOf("</think>", StringComparison.Ordinal);
                if (endThink >= 0) body = body.Substring(endThink + 8);
                else return result; // unfinished thinking -> no tool calls
            }

            var ser = Paths.CreateSerializer();
            var tcRx = new Regex(@"<tool_call>\s*([\s\S]*?)\s*</tool_call>", RegexOptions.Compiled);
            var fnRx = new Regex(@"<function=([^>\r\n]+)>\s*([\s\S]*?)\s*</function>", RegexOptions.Compiled);
            var pmRx = new Regex(@"<parameter=([^>\r\n]+)>\r?\n?([\s\S]*?)\r?\n?</parameter>", RegexOptions.Compiled);

            int idx = 0;
            foreach (Match m in tcRx.Matches(body))
            {
                string inner = m.Groups[1].Value.Trim();
                Match fm = fnRx.Match(inner);
                if (fm.Success)
                {
                    string fnName = fm.Groups[1].Value.Trim();
                    string fnBody = fm.Groups[2].Value;
                    var args = new Dictionary<string, object>();
                    foreach (Match pm in pmRx.Matches(fnBody))
                    {
                        string pKey = pm.Groups[1].Value.Trim();
                        string pVal = pm.Groups[2].Value;
                        args[pKey] = CoerceArgValue(pKey, pVal);
                    }
                    result.Add(new Dictionary<string, object>
                    {
                        { "id", "call_" + idx + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) },
                        { "type", "function" },
                        { "function", new Dictionary<string, object> {
                            { "name", fnName },
                            { "arguments", ser.Serialize(args) }
                        } }
                    });
                    idx++;
                }
                else if (inner.StartsWith("{"))
                {
                    try
                    {
                        var jd = ser.Deserialize<Dictionary<string, object>>(inner);
                        string fnName = GetStr(jd, "name");
                        if (!string.IsNullOrEmpty(fnName))
                        {
                            object argsObj = jd.ContainsKey("arguments") ? jd["arguments"] : new Dictionary<string, object>();
                            string argsJson = argsObj is string ? (string)argsObj : ser.Serialize(argsObj);
                            result.Add(new Dictionary<string, object>
                            {
                                { "id", "call_" + idx + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) },
                                { "type", "function" },
                                { "function", new Dictionary<string, object> {
                                    { "name", fnName },
                                    { "arguments", argsJson }
                                } }
                            });
                            idx++;
                        }
                    }
                    catch { }
                }
            }
            return result;
        }

        private static object CoerceArgValue(string key, string val)
        {
            if (key == "x" || key == "y" || key == "x2" || key == "y2" || key == "delta")
            {
                int iv;
                if (int.TryParse(val.Trim(), out iv)) return iv;
            }
            return val;
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null) return v.ToString();
            return "";
        }
    }
}
