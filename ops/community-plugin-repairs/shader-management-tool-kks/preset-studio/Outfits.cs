using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ObjectType = KK_Plugins.MaterialEditor.MaterialEditorCharaController.ObjectType;

namespace Smt.Presets
{
    internal static class Outfits
    {
        private const int Version = 1;
        private const int MaxBytes = 1024 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        private sealed class Rule
        {
            internal (ObjectType Kind, int Slot, string Name) Part;
            internal string Shader, NewShader;
            internal bool KeepQueue;
            internal List<Edit> Edits;
        }

        internal static string Save(string directory, string name, List<Change> changes)
        {
            if (!ValidText(name)) throw new InvalidDataException("请填写搭配名称，去掉首尾空格和换行。");
            if (changes == null || changes.Count == 0) throw new InvalidDataException("请先选择要保存的材质组。");
            try
            {
                string root = Directory.CreateDirectory(Root(directory)).FullName;
                var source = changes[0]?.Target ?? throw new InvalidDataException("首个材质目标已失效，请重新选择。");
                var rules = new JArray();
                var textures = new JObject();
                var parts = new HashSet<(ObjectType, int, string)>();
                var keys = new HashSet<string>(StringComparer.Ordinal);
                int? coordinate = null;
                foreach (var change in changes)
                {
                    var target = change?.Target ?? throw new InvalidDataException("有材质目标已失效，请重新选择。");
                    if (target.Id != source.Id || target.IsItem != source.IsItem)
                        throw new InvalidDataException("每套搭配只能来自一个角色或一个物件，请分开保存。");
                    CheckTarget(target, ref coordinate);
                    if (!keys.Add(target.Key) || !parts.Add((target.Kind, target.Slot, target.Name)))
                        throw new InvalidDataException($"「{target.Name}」重复选中或同槽同名冲突，请合并后保存。");

                    string swap = change.NewShader == target.Shader ? "" : change.NewShader ?? "";
                    CheckSelector(target.Kind, target.Slot, target.Name, target.Shader, swap);
                    if (change.Edits == null || (change.Edits.Count == 0 && swap.Length == 0))
                        throw new InvalidDataException($"「{target.Name}」需要选择属性或切换着色器。");

                    // 纯换着色器没有属性。其余规则以原始预设文本保存，交给 LibraryJson 完整校验。
                    string recipe = "";
                    if (change.Edits.Count != 0)
                    {
                        recipe = LibraryJson.Encode(new Recipe
                        {
                            Name = target.Name, Category = "我的", Shader = swap.Length == 0 ? target.Shader : swap,
                            Edits = change.Edits
                        }, root);
                        CollectTextures(root, change.Edits, textures);
                    }
                    rules.Add(new JObject
                    {
                        ["Kind"] = target.Kind.ToString(), ["Slot"] = target.Slot, ["Name"] = target.Name,
                        ["Shader"] = target.Shader, ["NewShader"] = swap, ["KeepQueue"] = change.KeepQueue,
                        ["Recipe"] = recipe
                    });
                }
                var doc = new JObject
                {
                    ["Version"] = Version, ["Name"] = name, ["Rules"] = rules, ["Textures"] = textures
                };
                doc["Sha256"] = Digest(doc);
                byte[] data = Utf8.GetBytes(doc.ToString(Formatting.None));
                if (data.Length > MaxBytes) throw new InvalidDataException("单份搭配不能超过 1 MB，请拆分保存。");
                return WriteUnique(root, name, data);
            }
            catch (Exception ex) when (FileError(ex))
            {
                throw new IOException("保存搭配失败，请检查目录、文件名、贴图和写入权限。", ex);
            }
        }

        internal static List<Change> Load(string directory, string path, List<Target> targets, out string summary)
        {
            try
            {
                string root = Root(directory);
                JObject doc = ReadDocument(root, path);
                var rules = ReadRules(doc, root);
                return Match(Text(doc, "Name"), rules, targets, out summary);
            }
            catch (InvalidDataException ex) { summary = "搭配加载失败。" + ex.Message; }
            catch (DecoderFallbackException) { summary = "搭配文件编码无效，请使用 UTF-8。"; }
            catch (Exception ex) when (ex is JsonException || ex is OverflowException || ex is FormatException)
            {
                summary = "搭配文件格式或数值有误，请重新保存。";
            }
            catch (Exception ex) when (FileError(ex)) { summary = "无法读取搭配，请检查文件、贴图和目录访问权限。"; }
            return new List<Change>();
        }

        private static List<Rule> ReadRules(JObject doc, string root)
        {
            if (doc.Count != 4 || doc["Version"]?.Type != JTokenType.Integer || (int)doc["Version"] != Version)
                throw new InvalidDataException("搭配版本或字段无效，请使用当前版本保存的搭配。");
            if (!ValidText(Text(doc, "Name")) || !(doc["Rules"] is JArray entries) || entries.Count == 0 ||
                !(doc["Textures"] is JObject savedTextures))
                throw new InvalidDataException("缺少搭配名称、规则或贴图清单。");
            if (savedTextures.Properties().Any(property => property.Value.Type != JTokenType.String))
                throw new InvalidDataException("贴图清单中的 SHA-256 字段无效。");
            foreach (var file in savedTextures.Properties())
            {
                string value = (string)file.Value;
                if (!Regex.IsMatch(value, "\\A[A-Za-z0-9+/]{43}\\x3d\\z", RegexOptions.CultureInvariant))
                    throw new InvalidDataException($"贴图「{file.Name}」的 SHA-256 字段无效。");
            }

            var rules = new List<Rule>();
            var parts = new HashSet<(ObjectType, int, string)>();
            var textures = new JObject();
            foreach (var token in entries)
            {
                if (!(token is JObject row) || row.Count != 7 || row["Slot"]?.Type != JTokenType.Integer ||
                    row["KeepQueue"]?.Type != JTokenType.Boolean)
                    throw new InvalidDataException($"第 {rules.Count + 1} 条规则字段不完整或类型错误。");
                if (row.Properties().Any(property => !new[] { "Kind", "Slot", "Name", "Shader", "NewShader", "KeepQueue", "Recipe" }.Contains(property.Name)))
                    throw new InvalidDataException($"第 {rules.Count + 1} 条规则包含无法识别的字段。");
                string type = Text(row, "Kind");
                if (!Enum.IsDefined(typeof(ObjectType), type)) throw new InvalidDataException("搭配规则的目标类型无效。");
                var kind = (ObjectType)Enum.Parse(typeof(ObjectType), type);
                int slot = (int)row["Slot"];
                string name = Text(row, "Name"), shader = Text(row, "Shader"), swap = Text(row, "NewShader");
                CheckSelector(kind, slot, name, shader, swap);
                if (rules.Count != 0 && (rules[0].Part.Kind == ObjectType.Unknown) != (kind == ObjectType.Unknown))
                    throw new InvalidDataException("同一搭配不能混合角色和物件规则。");
                if (!parts.Add((kind, slot, name))) throw new InvalidDataException($"「{name}」存在重复或冲突的搭配规则。");

                var rule = new Rule
                {
                    Part = (kind, slot, name), Shader = shader, NewShader = swap.Length == 0 ? null : swap,
                    KeepQueue = (bool)row["KeepQueue"], Edits = new List<Edit>()
                };
                string recipe = Text(row, "Recipe");
                if (recipe.Length != 0)
                {
                    var decoded = LibraryJson.Decode(recipe, root);
                    if (decoded.Name != name || decoded.Shader != (rule.NewShader ?? shader))
                        throw new InvalidDataException($"「{name}」的属性预设与目标材质或着色器不符。");
                    rule.Edits = decoded.Edits;
                    CollectTextures(root, rule.Edits, textures);
                }
                else if (rule.NewShader == null) throw new InvalidDataException($"「{name}」缺少属性和新着色器。");
                rules.Add(rule);
            }
            foreach (var file in textures.Properties())
                if (!JToken.DeepEquals(savedTextures[file.Name], file.Value))
                    throw new InvalidDataException($"贴图「{file.Name}」已变化或缺少校验信息，请核对后重新保存。");
            if (textures.Count != savedTextures.Count) throw new InvalidDataException("贴图清单与搭配规则不一致。");
            foreach (var rule in rules)
                foreach (var edit in rule.Edits.Where(edit => edit.Kind == ValueKind.Texture))
                {
                    edit.TextureData = TxValidation.ReadImage(root, edit.File);
                    edit.TextureDataFile = edit.File;
                    string actual = TextureHash(edit.TextureData);
                    if (!string.Equals((string)savedTextures[edit.File], actual, StringComparison.Ordinal))
                        throw new InvalidDataException($"贴图「{edit.File}」已变化或缺失，请核对后重新保存搭配。");
                }
            return rules;
        }

        private static List<Change> Match(string name, List<Rule> rules, List<Target> targets, out string summary)
        {
            var changes = new List<Change>();
            bool item = rules[0].Part.Kind == ObjectType.Unknown;
            var owners = (targets ?? new List<Target>()).Where(t => t != null && t.IsItem == item).GroupBy(t => t.Id).ToList();
            if (owners.Count == 0 || (item && owners.Count != 1))
            {
                summary = item ? "物件搭配需要单独选中一个物件，避免误选同名材质。" : "当前没有角色目标，请选中角色后重新扫描。";
                return changes;
            }

            int matched = 0;
            var issues = new List<string>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var owner in owners)
            {
                // ME 在同一对象内按部位、槽位和材质名分组。先排除多义目标，再检查原着色器。
                var byPart = owner.ToLookup(t => (t.Kind, t.Slot, t.Name));
                var plan = new List<Change>();
                int? coordinate = null;
                try
                {
                    foreach (var rule in rules)
                    {
                        var candidates = byPart[rule.Part].Take(2).ToArray();
                        string label = Label(rule);
                        if (candidates.Length == 0) throw new InvalidDataException("缺少" + label);
                        if (candidates.Length > 1) throw new InvalidDataException(label + "有多个同名目标，无法确定");
                        var target = candidates[0];
                        CheckTarget(target, ref coordinate);
                        if (target.Shader != rule.Shader)
                            throw new InvalidDataException($"{label}原着色器不符，需要「{rule.Shader}」，当前为「{target.Shader}」");
                        plan.Add(new Change
                        {
                            Target = target, NewShader = rule.NewShader, KeepQueue = rule.KeepQueue,
                            Edits = rule.Edits.Select(edit => edit.Copy()).ToList()
                        });
                    }
                }
                catch (InvalidDataException ex)
                {
                    issues.Add($"「{owner.First().Owner}」#{owner.Key} {ex.Message}");
                    continue;
                }
                foreach (var change in plan)
                    if (!used.Add(change.Target.Key)) throw new InvalidDataException("多个规则指向同一材质组，请重新扫描。");
                changes.AddRange(plan);
                matched++;
            }
            string unit = item ? "个物件" : "名角色";
            summary = $"搭配「{name}」匹配 {matched} {unit}，共 {changes.Count} 组材质。";
            if (issues.Count != 0) summary += $"整套跳过 {issues.Count} {unit}。" + string.Join("；", issues.Take(3));
            return changes;
        }

        // 加载时旧预览可能仍占用材质槽。Preview.Show 解绑后才由事务层检查实际实例。
        private static void CheckTarget(Target target, ref int? coordinate)
        {
            if (target.Blocked) throw new InvalidDataException($"「{target.Name}」存在冲突，{target.Conflict}");
            if (target.Id < 0 || string.IsNullOrWhiteSpace(target.Key) || target.Coordinate < 0)
                throw new InvalidDataException("材质目标无效，请重新扫描。");
            if (target.Kind != ObjectType.Clothing && target.Kind != ObjectType.Accessory) return;
            if (coordinate.HasValue && coordinate.Value != target.Coordinate)
                throw new InvalidDataException("同一角色的服装和饰品来自不同穿搭，请重新扫描。");
            coordinate = target.Coordinate;
        }

        private static void CheckSelector(ObjectType kind, int slot, string name, string shader, string swap)
        {
            if (kind != ObjectType.Character && kind != ObjectType.Hair && kind != ObjectType.Clothing &&
                kind != ObjectType.Accessory && kind != ObjectType.Unknown)
                throw new InvalidDataException("不支持该材质目标类型。");
            if (slot < 0 || ((kind == ObjectType.Character || kind == ObjectType.Unknown) && slot != 0) || !ValidText(name))
                throw new InvalidDataException("搭配的材质名称或槽位无效。");
            if (!ValidShader(shader) || (swap.Length != 0 && (!ValidShader(swap) || swap == shader)))
                throw new InvalidDataException($"「{name}」的原着色器或新着色器无效。");
        }

        private static string Label(Rule rule)
        {
            string part = rule.Part.Kind switch
            {
                ObjectType.Character => "身体", ObjectType.Hair => "头发", ObjectType.Clothing => "服装",
                ObjectType.Accessory => "饰品", _ => "物件"
            };
            return $"{part}第 {rule.Part.Slot + 1L} 槽「{rule.Part.Name}」";
        }

        private static bool ValidText(string value) => !string.IsNullOrWhiteSpace(value) && value.Trim() == value && !value.Any(char.IsControl);
        private static bool ValidShader(string value) => ValidText(value) && !value.Contains("*") && !value.Contains("?");

        private static string Text(JObject obj, string field)
        {
            if (obj[field]?.Type != JTokenType.String) throw new InvalidDataException($"字段 {field} 缺失或类型错误。");
            return (string)obj[field];
        }

        private static void CollectTextures(string root, List<Edit> edits, JObject hashes)
        {
            // 调用前 LibraryJson 已验证同目录文件名、扩展名、文件存在且不是链接。
            foreach (var edit in edits.Where(e => e.Kind == ValueKind.Texture))
            {
                var diskData = TxValidation.ReadImage(root, edit.File);
                if (edit.TextureData != null && edit.TextureDataFile == edit.File &&
                    !string.Equals(TextureHash(edit.TextureData), TextureHash(diskData), StringComparison.Ordinal))
                    throw new InvalidDataException($"贴图「{edit.File}」已在搭配加载后发生变化，请恢复原文件或重新载入后保存。");
                if (edit.TextureData == null || edit.TextureDataFile != edit.File)
                {
                    edit.TextureData = diskData;
                    edit.TextureDataFile = edit.File;
                }
                string hash = TextureHash(edit.TextureData);
                if (hashes[edit.File] != null)
                {
                    if (!string.Equals((string)hashes[edit.File], hash, StringComparison.Ordinal))
                        throw new InvalidDataException($"贴图「{edit.File}」在搭配规则中内容不一致。");
                    continue;
                }
                hashes[edit.File] = hash;
            }
        }

        private static string TextureHash(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(bytes));
        }

        private static string Digest(JObject doc)
        {
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Utf8.GetBytes(doc.ToString(Formatting.None))));
        }

        private static string Root(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new InvalidDataException("请指定预设库目录。");
            return Path.GetFullPath(directory);
        }

        private static JObject ReadDocument(string root, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException("请选择搭配文件。");
            string file = Path.GetFileName(path);
            if (file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || LibraryJson.IsDeviceName(file) ||
                !string.Equals(Path.GetExtension(file), ".look", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择有效的 .look 搭配文件。");
            string full = Path.GetFullPath(Path.Combine(root, file));
            if (path != file && !string.Equals(full, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("搭配文件必须直接位于预设库目录内。");
            if (!File.Exists(full)) throw new InvalidDataException("找不到搭配文件，请刷新列表。");
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("请选择搭配文件本身，不能使用链接。");
            string text;
            using (var reader = new BinaryReader(File.OpenRead(full)))
            {
                long length = reader.BaseStream.Length;
                if (length > MaxBytes) throw new InvalidDataException("搭配文件超过 1 MB。");
                byte[] data = reader.ReadBytes((int)length);
                if (data.Length != length) throw new InvalidDataException("搭配文件读取不完整。");
                text = Utf8.GetString(data);
            }
            using (var reader = new JsonTextReader(new StringReader(text)) { MaxDepth = 8, DateParseHandling = DateParseHandling.None })
            {
                JObject doc = JObject.Load(reader);
                // 只接受本库写出的格式，避免重复字段在 JObject 解析时被悄悄覆盖。
                if (reader.Read() || text != doc.ToString(Formatting.None)) throw new InvalidDataException("搭配文件格式已改变或包含重复字段。");
                string hash = Text(doc, "Sha256");
                doc.Remove("Sha256");
                if (hash != Digest(doc)) throw new InvalidDataException("搭配文件校验失败，内容已改变或损坏。");
                return doc;
            }
        }

        private static string WriteUnique(string root, string name, byte[] data)
        {
            var invalid = Path.GetInvalidFileNameChars();
            string stem = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd(' ', '.');
            if (stem.Length == 0) stem = "搭配";
            if (LibraryJson.IsDeviceName(stem)) stem = "_" + stem;
            string temp = Path.Combine(root, Path.GetRandomFileName() + ".tmp");
            var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (stream) stream.Write(data, 0, data.Length);
                for (int index = 1; ; index++)
                {
                    string destination = Path.Combine(root, index == 1 ? stem + ".look" : $"{stem} ({index}).look");
                    try
                    {
                        File.Move(temp, destination);
                        return destination;
                    }
                    catch (IOException) when (File.Exists(destination) || Directory.Exists(destination)) { }
                }
            }
            catch
            {
                File.Delete(temp);
                throw;
            }
        }

        private static bool FileError(Exception ex) => ex is IOException || ex is UnauthorizedAccessException ||
            ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException || ex is CryptographicException;
    }
}
