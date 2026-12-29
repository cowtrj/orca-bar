using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

internal sealed class Preset
{
    public string Title { get; set; }
    public string Agent { get; set; }
    public string Model { get; set; }
    public string Effort { get; set; }
    public string Text { get; set; }
    public string CustomText { get; set; }
    public string Accent { get; set; }
    public string SwitchHotkey { get; set; }
    public string FillHotkey { get; set; }
}

internal static class ModelOptions
{
    internal static readonly string[] Levels = { "Low", "Medium", "High", "Extra high", "Max", "Ultra", "Persistent" };
    internal static int Rank(string value)
    {
        switch (value.Trim().ToLowerInvariant()) {
            case "med": return 1;
            case "xhigh": case "extra high": case "extra-high": case "极高": return 3;
            case "极致": return 5;
            case "持续": return 6;
            default: return Array.FindIndex(Levels, x => x.Equals(value, StringComparison.OrdinalIgnoreCase));
        }
    }
    internal static bool IsGpt(string model) { return model.StartsWith("GPT-", StringComparison.Ordinal); }
    internal static int MaxRank(string model)
    {
        if (!IsGpt(model)) return 2;
        return model == "GPT-6.2-Astra" ? 5 : 6;
    }
}

internal static class Presets
{
    static readonly string[] Accents = { "#2D7FF9", "#1F232B", "#10B981", "#7C3AED" };
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    static readonly object WriteGate = new object();

    public static List<Preset> Load(string path)
    {
        string snapshot;
        return Load(path, out snapshot);
    }

    public static List<Preset> Load(string path, out string snapshot)
    {
        snapshot = null;
        try {
            var source = Utf8.GetString(File.ReadAllBytes(path));
            JsonValue entries;
            var presets = Parse(source, out entries);
            snapshot = source;
            return presets;
        }
        catch (FileNotFoundException e) { throw new InvalidDataException("找不到 presets.json", e); }
        catch (IOException e) { throw new InvalidDataException("无法读取 presets.json", e); }
        catch (UnauthorizedAccessException e) { throw new InvalidDataException("没有权限读取 presets.json", e); }
        catch (DecoderFallbackException e) { throw new InvalidDataException("请用 UTF-8 保存 presets.json", e); }
        catch (ArgumentException e) { throw new InvalidDataException("配置路径无效", e); }
    }

    // JavaScriptSerializer accepts non-JSON syntax and silently merges duplicate
    // keys. Keep spans so untouched rows and extension values (including numbers
    // outside .NET's precision range) can be copied verbatim during edits.
    sealed class JsonValue
    {
        public int Start, End;
        public string Text;
        public Dictionary<string, JsonValue> Members;
        public List<JsonValue> Items;
        public string Raw(string source) { return source.Substring(Start, End - Start); }
    }

    sealed class JsonReader
    {
        static readonly Regex Quoted = new Regex(@"\G""(?>[^""\\\x00-\x1F]+|\\(?:[""\\/bfnrt]|u[0-9a-fA-F]{4}))*""");
        static readonly Regex Scalar = new Regex(@"\G(?:true|false|null|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[Ee][+-]?[0-9]+)?)");
        readonly string source;
        int pos;

        public JsonReader(string source) { this.source = source; }
        public JsonValue Read()
        {
            if (source.Length > 2097152) throw new InvalidDataException("presets.json 过大");
            if (source.Length > 0 && source[0] == '\uFEFF') pos++;
            var root = Value(0);
            Space();
            if (pos != source.Length) throw Error();
            return root;
        }
        InvalidDataException Error() { return new InvalidDataException("presets.json 格式错误，位置 " + (pos + 1)); }
        void Space()
        {
            while (pos < source.Length && " \r\n\t".IndexOf(source[pos]) >= 0) pos++;
        }
        bool Take(char token)
        {
            Space();
            if (pos >= source.Length || source[pos] != token) return false;
            pos++;
            return true;
        }
        string StringToken()
        {
            Space();
            var match = Quoted.Match(source, pos);
            if (!match.Success) throw Error();
            var text = Regex.Unescape(source.Substring(pos + 1, match.Length - 2));
            try { Utf8.GetByteCount(text); } // Reject unpaired escaped surrogates.
            catch (EncoderFallbackException) { throw Error(); }
            pos += match.Length;
            return text;
        }
        JsonValue Value(int depth)
        {
            Space();
            if (depth > 64 || pos >= source.Length) throw Error();
            var value = new JsonValue { Start = pos };
            if (Take('{')) {
                value.Members = new Dictionary<string, JsonValue>();
                if (!Take('}')) {
                    do {
                        var key = StringToken();
                        if (value.Members.ContainsKey(key))
                            throw new InvalidDataException("presets.json 有重复字段，位置 " + pos);
                        if (!Take(':')) throw Error();
                        value.Members.Add(key, Value(depth + 1));
                    } while (Take(','));
                    if (!Take('}')) throw Error();
                }
            } else if (Take('[')) {
                value.Items = new List<JsonValue>();
                if (!Take(']')) {
                    do { value.Items.Add(Value(depth + 1)); } while (Take(','));
                    if (!Take(']')) throw Error();
                }
            } else if (source[pos] == '"') {
                value.Text = StringToken();
            } else {
                var match = Scalar.Match(source, pos);
                if (!match.Success) throw Error();
                pos += match.Length;
            }
            value.End = pos;
            return value;
        }
    }

    static List<Preset> Parse(string json, out JsonValue entries)
    {
        var root = new JsonReader(json).Read();
        if (root.Members == null || !root.Members.TryGetValue("presets", out entries) || entries.Items == null)
            throw new InvalidDataException("presets.json 需要 presets 数组");

        var result = new List<Preset>();
        var shortcuts = new HashSet<uint>();
        foreach (var entry in entries.Items)
        {
            var prefix = "预设 " + (result.Count + 1) + " ";
            if (entry.Members == null) throw new InvalidDataException(prefix + "应为 JSON 对象");
            var row = entry.Members.ToDictionary(pair => pair.Key, pair => (object)pair.Value.Text);

            string model = Field(row, "model", prefix);
            bool gpt = ModelOptions.IsGpt(model);
            if ((!model.StartsWith("Gemini ", StringComparison.Ordinal) && !gpt) || model.Contains(",") || model.Length<=4)
                throw new InvalidDataException(prefix + "请使用完整 Gemini 或 GPT- 模型名");
            string agent = gpt ? "codex" : "agy";
            foreach (string key in new[] { "agent", "icon" }) {
                string configured = Field(row, key, prefix, agent).ToLowerInvariant();
                if (configured == "antigravity") configured = "agy";
                if (configured != agent)
                    throw new InvalidDataException(prefix + key + " 与模型不匹配，应为 " + agent);
            }
            string effort = Field(row, "effort", prefix);
            int rank = ModelOptions.Rank(effort);
            if (rank < 0 || rank > ModelOptions.MaxRank(model))
                throw new InvalidDataException(prefix + "的模型或思考档位不匹配");
            string level = ModelOptions.Levels[rank];
            string fallback = (gpt ? model : model.Substring("Gemini ".Length)) + " " + level;
            string title = Field(row, "title", prefix, fallback);
            title = Field(row, "label", prefix, title);
            string custom = Field(row, "text", prefix, "");
            result.Add(new Preset {
                Model = model,
                Effort = level,
                Agent = agent,
                Title = Field(row, "name", prefix, title),
                CustomText = custom,
                Text = custom.Length == 0 ? model + " (" + level + ")" : custom,
                Accent = Accent(row, prefix, result.Count),
                SwitchHotkey = Shortcut(row, "switchHotkey", prefix, shortcuts),
                FillHotkey = Shortcut(row, "fillHotkey", prefix, shortcuts)
            });
        }
        return result;
    }

    internal static void Append(string path, string name, string agent, string model, string effort,
                                string text, string switchHotkey)
    {
        lock (WriteGate) {
            string source = null;
            if (File.Exists(path)) Load(path, out source);
            Save(path, source, -1, name, agent, model, effort, text, switchHotkey, "");
        }
    }

    internal static string Save(string path, string snapshot, int index, string name, string agent,
                                string model, string effort, string text, string switchHotkey, string fillHotkey)
    {
        return Change(path, snapshot, index, index == -1, (rows, current) => {
            var serializer = new JavaScriptSerializer();
            var fields = current == null ? new Dictionary<string, string>() :
                current.Members.ToDictionary(pair => pair.Key, pair => pair.Value.Raw(snapshot));
            string title = fields.ContainsKey("name") ? "name" : fields.ContainsKey("label") ? "label" :
                fields.ContainsKey("title") ? "title" : "name";
            fields[title] = serializer.Serialize(name);
            if (fields.ContainsKey("agent") || !fields.ContainsKey("icon")) fields["agent"] = serializer.Serialize(agent);
            if (fields.ContainsKey("icon")) fields["icon"] = serializer.Serialize(agent);
            fields["model"] = serializer.Serialize(model);
            fields["effort"] = serializer.Serialize(effort);
            Action<string, string> optional = (key, value) => {
                if (String.IsNullOrWhiteSpace(value)) fields.Remove(key);
                else fields[key] = serializer.Serialize(value);
            };
            optional("text", text);
            optional("switchHotkey", switchHotkey);
            optional("fillHotkey", fillHotkey);

            var entry = "{" + String.Join(", ", fields.Select(f => serializer.Serialize(f.Key) + ": " + f.Value)) + "}";
            if (index < 0) rows.Add(entry);
            else rows[index] = entry;
        });
    }

    internal static string Delete(string path, string snapshot, int index)
    {
        return Change(path, snapshot, index, false, (rows, current) => rows.RemoveAt(index));
    }

    internal static string Move(string path, string snapshot, int index, int delta)
    {
        return Change(path, snapshot, index, false, (rows, current) => {
            if ((delta != -1 && delta != 1) || index + delta < 0 || index + delta >= rows.Count)
                throw new InvalidDataException("预设已在边界，无法移动");
            var entry = rows[index];
            rows[index] = rows[index + delta];
            rows[index + delta] = entry;
        });
    }

    // Only a new entry may create a missing file. All other changes address
    // a row in the exact version displayed by the UI, never a stale index.
    static string Change(string path, string snapshot, int index, bool append, Action<List<string>, JsonValue> mutate)
    {
        lock (WriteGate)
        {
            string temp = null;
            try
            {
                path = Path.GetFullPath(path);
                const string stale = "配置已被修改，请重新加载后再操作";
                if (snapshot == null && (!append || File.Exists(path))) throw new InvalidDataException(stale);
                var source = snapshot ?? "{\r\n  \"presets\": []\r\n}\r\n";
                JsonValue entries;
                Parse(source, out entries);
                if (!append && (index < 0 || index >= entries.Items.Count)) throw new InvalidDataException("预设序号无效");
                var rows = entries.Items.Select(row => row.Raw(source)).ToList();
                mutate(rows, append ? null : entries.Items[index]);
                string nl = source.Contains("\r\n") ? "\r\n" : "\n";
                string body = rows.Count == 0 ? "" : nl + "    " + String.Join("," + nl + "    ", rows) + nl + "  ";
                string candidate = source.Substring(0, entries.Start + 1) + body + source.Substring(entries.End - 1);
                Parse(candidate, out entries); // Includes duplicate hotkeys across all rows.
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(temp, candidate, Utf8);
                if (snapshot == null) {
                    File.Move(temp, path); // Fails if a different writer created it first.
                } else {
                    // Deny in-place writes during the final comparison and replacement.
                    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) {
                        if (!Utf8.GetBytes(snapshot).SequenceEqual(File.ReadAllBytes(path)))
                            throw new InvalidDataException(stale);
                        File.Replace(temp, path, null);
                    }
                }
                temp = null;
                return candidate;
            }
            catch (FileNotFoundException e) { throw new InvalidDataException("配置已被移除，请重新加载后再操作", e); }
            catch (IOException e) { throw new InvalidDataException("无法保存 presets.json，请检查文件占用或目录权限", e); }
            catch (UnauthorizedAccessException e) { throw new InvalidDataException("没有权限保存 presets.json", e); }
            catch (EncoderFallbackException e) { throw new InvalidDataException("预设含无效的 Unicode 字符", e); }
            catch (ArgumentException e) { throw new InvalidDataException("预设内容或路径无效", e); }
            catch (InvalidOperationException e) { throw new InvalidDataException("无法写入预设，请检查配置大小", e); }
            finally {
                if (temp != null) {
                    try { File.Delete(temp); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
    }

    static string Accent(JsonObject row, string prefix, int index)
    {
        object raw;
        if (!row.TryGetValue("accent", out raw)) return Accents[index % Accents.Length];
        string color = raw as string;
        if (color == null || color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit))
            throw new InvalidDataException(prefix + "accent 须为 #RRGGBB 格式");
        return color;
    }

    static string Field(JsonObject row, string key, string prefix, string fallback = null)
    {
        object raw;
        if (!row.TryGetValue(key, out raw) && fallback != null) return fallback;
        string value = raw as string;
        if (String.IsNullOrWhiteSpace(value) || value.Any(c => Char.IsControl(c) || c == '\u2028' || c == '\u2029'))
            throw new InvalidDataException(prefix + key + " 须为非空单行文本");
        return key == "text" ? value : value.Trim();
    }

    static string Shortcut(JsonObject row, string key, string prefix, HashSet<uint> shortcuts)
    {
        string spec = Field(row, key, prefix, "");
        if (spec.Length == 0) return "";
        uint modifiers, vk;
        if (!Hotkey.TryParse(spec, out modifiers, out vk))
            throw new InvalidDataException(prefix + key + " 无效，示例 Ctrl+Alt+1");
        if (!shortcuts.Add((modifiers << 16) | vk))
            throw new InvalidDataException(prefix + key + " 与其他快捷键重复");
        return spec;
    }
}

internal static class Hotkey
{
    // RegisterHotKey flags. MOD_NOREPEAT is set by the registration code.
    public static bool TryParse(string spec, out uint modifiers, out uint vk)
    {
        modifiers = vk = 0;
        if (String.IsNullOrEmpty(spec) || spec.Any(c => c < ' ' || c > '~')) return false;
        string[] parts = spec.ToUpperInvariant().Split('+');
        uint mask = 0;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            uint flag;
            switch (parts[i].Trim())
            {
                case "ALT": flag = 1; break;
                case "CTRL": flag = 2; break;
                case "SHIFT": flag = 4; break;
                default: return false;
            }
            if ((mask & flag) != 0) return false;
            mask |= flag;
        }
        if ((mask & 3) == 0) return false;

        string key = parts[parts.Length - 1].Trim();
        if (key.Length == 1 && Char.IsLetterOrDigit(key[0])) vk = key[0];
        else
        {
            uint number;
            if (key.Length < 2 || key.Length > 3 || key[0] != 'F' || key[1] == '0' ||
                !key.Substring(1).All(Char.IsDigit) || !UInt32.TryParse(key.Substring(1), out number) ||
                number < 1 || number > 12) return false;
            vk = 0x70 + number - 1;
        }
        modifiers = mask;
        return true;
    }
}
