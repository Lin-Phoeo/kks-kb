using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Smt.Presets
{
    internal static class LibraryJson
    {
        private const int Version = 1;
        private sealed class PresetReader : JsonTextReader
        {
            private readonly Stack<HashSet<string>> fields = new Stack<HashSet<string>>();

            public PresetReader(string text) : base(new StringReader(text))
            {
                MaxDepth = 12;
                DateParseHandling = DateParseHandling.None;
            }

            public override bool Read()
            {
                if (!base.Read()) return false;
                if ((TokenType == JsonToken.PropertyName || TokenType == JsonToken.String) && QuoteChar != '"')
                    throw new InvalidDataException("预设需要标准 JSON 字符串和字段名。");
                if (TokenType == JsonToken.StartObject) fields.Push(new HashSet<string>(StringComparer.Ordinal));
                if (TokenType == JsonToken.EndObject) fields.Pop();
                if (TokenType == JsonToken.PropertyName && !fields.Peek().Add((string)Value))
                    throw new InvalidDataException($"字段 {Path} 重复，请只填写一次。");
                if (TokenType == JsonToken.Comment || TokenType == JsonToken.StartConstructor || TokenType == JsonToken.Undefined)
                    throw new InvalidDataException("预设需要标准 JSON 格式。");
                return true;
            }
        }
        private static readonly string[] Categories = { "衣料", "金属", "头发", "袜子", "阴影", "我的" };
        private static readonly Regex NumberLiteral = new Regex(@"\A-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant);

        internal static string Encode(Recipe recipe, string root)
        {
            Validate(recipe, root);
            var edits = new JArray();
            foreach (Edit edit in recipe.Edits)
            {
                var entry = new JObject
                {
                    ["Name"] = edit.Name,
                    ["Kind"] = edit.Kind.ToString(),
                    ["Op"] = edit.Op.ToString()
                };
                if (edit.Kind == ValueKind.Texture) entry["File"] = edit.File;
                else entry["Values"] = new JArray(edit.Values);
                edits.Add(entry);
            }
            return new JObject
            {
                ["Version"] = Version, ["Name"] = recipe.Name, ["Category"] = recipe.Category,
                ["Shader"] = recipe.Shader, ["Edits"] = edits
            }.ToString(Formatting.Indented);
        }

        internal static Recipe Decode(string json, string root)
        {
            ValidateNumberLiterals(json);
            JObject doc;
            using (var reader = new PresetReader(json))
            {
                doc = JObject.Load(reader);
                if (reader.Read()) throw new InvalidDataException("每个 JSON 文件只能放一份预设。");
            }
            if (doc["Version"]?.Type != JTokenType.Integer || doc["Version"].ToString() != Version.ToString())
                throw new InvalidDataException($"缺少版本或版本不受支持，Version 应为整数 {Version}。");
            CheckFields(doc, "Version", "Name", "Category", "Shader", "Edits");
            var recipe = new Recipe
            {
                Name = Text(doc, "Name"), Category = Text(doc, "Category"), Shader = Text(doc, "Shader")
            };
            if (!(doc["Edits"] is JArray edits)) throw new InvalidDataException("Edits 应为属性列表。");
            foreach (JToken token in edits)
            {
                if (!(token is JObject entry)) throw new InvalidDataException($"{token.Path} 应为一条属性设置。");
                var edit = new Edit
                {
                    Name = Text(entry, "Name"), Kind = EnumField<ValueKind>(entry, "Kind"), Op = EnumField<Mode>(entry, "Op")
                };
                if (edit.Kind == ValueKind.Texture)
                {
                    CheckFields(entry, "Name", "Kind", "Op", "File");
                    edit.File = Text(entry, "File");
                }
                else
                {
                    CheckFields(entry, "Name", "Kind", "Op", "Values");
                    if (!(entry["Values"] is JArray values))
                        throw new InvalidDataException($"{entry.Path} 的 Values 应为数字数组。");
                    edit.Values = values.Select(v => Number(v, edit.Kind)).ToArray();
                }
                recipe.Edits.Add(edit);
            }
            Validate(recipe, root);
            return recipe;
        }

        private static void CheckFields(JObject obj, params string[] fields)
        {
            foreach (var property in obj.Properties())
                if (!fields.Contains(property.Name)) throw new InvalidDataException($"无法识别字段 {property.Path}，请检查拼写。");
        }

        private static string Text(JObject obj, string field)
        {
            if (obj[field]?.Type != JTokenType.String)
                throw new InvalidDataException($"{obj.Path} 缺少 {field} 或内容不是字符串。");
            return (string)obj[field];
        }

        private static T EnumField<T>(JObject obj, string field) where T : struct, Enum
        {
            string value = Text(obj, field);
            if (!Enum.IsDefined(typeof(T), value))
                throw new InvalidDataException($"{obj.Path}.{field} 请填写 {string.Join("、", Enum.GetNames(typeof(T)))} 中的一项。");
            return (T)Enum.Parse(typeof(T), value);
        }

        private static float Number(JToken token, ValueKind kind)
        {
            if (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)
                throw new InvalidDataException($"{token.Path} 请填写数字，去掉引号。");
            double number = (double)token;
            float value = (float)number;
            if (float.IsInfinity(value) || float.IsNaN(value) || (number != 0 && value == 0))
                throw new InvalidDataException($"{token.Path} 超出单精度有限数值范围。");
            if ((kind == ValueKind.Keyword || kind == ValueKind.Queue) && Math.Truncate(number) != number)
                throw new InvalidDataException($"{token.Path} 必须是整数。");
            return value;
        }

        private static void ValidateNumberLiterals(string json)
        {
            if (json == null) throw new InvalidDataException("预设内容为空。");
            bool inString = false, escaped = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') { inString = true; continue; }
                if (c == ',')
                {
                    int next = i + 1;
                    while (next < json.Length && char.IsWhiteSpace(json[next])) next++;
                    if (next < json.Length && (json[next] == ']' || json[next] == '}'))
                        throw new InvalidDataException("预设需要标准 JSON 格式，不能有多余逗号。");
                }
                if ((c < '0' || c > '9') && c != '-' && c != '+' && c != '.') continue;

                int start = i;
                while (i + 1 < json.Length && !NumberDelimiter(json[i + 1])) i++;
                string literal = json.Substring(start, i - start + 1);
                if (!NumberLiteral.IsMatch(literal))
                    throw new InvalidDataException("数字格式无效，请使用标准 JSON 数字格式。");

                int exponent = literal.IndexOfAny(new[] { 'e', 'E' });
                int significandEnd = exponent < 0 ? literal.Length : exponent;
                bool nonzero = false;
                for (int j = 0; j < significandEnd; j++)
                    if (literal[j] >= '1' && literal[j] <= '9') { nonzero = true; break; }
                if (!double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ||
                    double.IsInfinity(value) || double.IsNaN(value) || (nonzero && value == 0))
                    throw new InvalidDataException("数字超出可读范围或精度下溢。");
            }
        }

        private static bool NumberDelimiter(char c) => char.IsWhiteSpace(c) || c == ',' || c == ']' || c == '}' ||
            c == ':' || c == '[' || c == '{' || c == '"';

        private static void Validate(Recipe recipe, string root)
        {
            if (recipe == null) throw new InvalidDataException("请选择一份预设。");
            if (!ValidText(recipe.Name)) throw new InvalidDataException("请填写预设名称，去掉首尾空格和换行。");
            if (!Categories.Contains(recipe.Category))
                throw new InvalidDataException("Category 请填写" + string.Join("、", Categories) + "中的一项。");
            if (recipe.Shader != "" && (!ValidText(recipe.Shader) || recipe.Shader.IndexOfAny(new[] { '*', '?' }) >= 0))
                throw new InvalidDataException("Shader 请填写完整名称，通用预设请填空字符串 \"\"。");
            if (recipe.Edits == null || recipe.Edits.Count == 0) throw new InvalidDataException("请至少选一个属性加入 Edits。");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < recipe.Edits.Count; i++)
            {
                Edit edit = recipe.Edits[i];
                if (edit == null || !ValidText(edit.Name)) throw new InvalidDataException($"Edits[{i}] 请填写属性名 Name。");
                if (!Enum.IsDefined(typeof(ValueKind), edit.Kind) || !Enum.IsDefined(typeof(Mode), edit.Op))
                    throw new InvalidDataException($"{edit.Name} 的属性类型或操作无效。");
                if (!seen.Add(edit.Kind + ":" + edit.Name)) throw new InvalidDataException($"{edit.Name} 存在重复的 {edit.Kind} 设置。");
                if (edit.Kind != ValueKind.Float && edit.Op != Mode.Set)
                    throw new InvalidDataException($"{edit.Name} 的 Op 只能用 Set，加减和乘倍数仅适用于 Float。");
                if (edit.Kind == ValueKind.Texture) ValidateTexture(edit, root);
                else ValidateValues(edit);
            }
        }

        private static bool ValidText(string text) => !string.IsNullOrWhiteSpace(text) && text.Trim() == text && !text.Any(char.IsControl);

        private static void ValidateValues(Edit edit)
        {
            if (!string.IsNullOrEmpty(edit.File)) throw new InvalidDataException($"{edit.Name} 只有贴图能填写 File。");
            int size = edit.Kind switch
            {
                ValueKind.Color or ValueKind.Vector => 4,
                ValueKind.Offset or ValueKind.Scale => 2,
                _ => 1
            };
            if (edit.Values == null || edit.Values.Length != size || edit.Values.Any(v => float.IsNaN(v) || float.IsInfinity(v)))
                throw new InvalidDataException($"{edit.Name} 的 Values 应包含 {size} 个有限数字。");
            float value = edit.Values[0];
            if (edit.Kind == ValueKind.Keyword && value != 0 && value != 1)
                throw new InvalidDataException($"{edit.Name} 开关值只能是 0 或 1。");
            if (edit.Kind == ValueKind.Queue && (edit.Name != "RenderQueue" || value < -1 || value > 5000 || value != Math.Truncate(value)))
                throw new InvalidDataException("队列的 Name 必须为 RenderQueue，值为 0 到 5000 的整数或 -1（着色器默认）。");
        }

        internal static bool IsDeviceName(string name) => Regex.IsMatch(name.Split('.')[0].TrimEnd(),
            @"\A(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static void ValidateTexture(Edit edit, string root)
        {
            string file = edit.File;
            if (edit.Values != null && edit.Values.Length != 0)
                throw new InvalidDataException($"{edit.Name} 贴图只填 File，请去掉 Values。");
            if (!ValidText(file) || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || file.EndsWith(".") || IsDeviceName(file))
                throw new InvalidDataException($"{edit.Name} 的 File 请填写预设库目录内的相对文件名，例如 织物.png。");
            string extension = Path.GetExtension(file).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg")
                throw new InvalidDataException($"{edit.Name} 请使用 PNG 或 JPG 贴图。");
            string path = Path.Combine(root, file);
            if (!File.Exists(path)) throw new InvalidDataException($"{edit.Name} 找不到 {file}，请将贴图放入预设库目录后刷新。");
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"{edit.Name} 请将贴图本身放入预设库目录，不能使用链接。");
        }
    }
}
