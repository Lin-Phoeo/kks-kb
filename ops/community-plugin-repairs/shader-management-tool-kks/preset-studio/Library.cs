using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace Smt.Presets
{
    public static class Library
    {
        private const int MaxBytes = 1024 * 1024;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public static List<Recipe> Builtins()
        {
            const string cloth = "Az/StandardClothCutout";
            const string item = "Az/StandardItemCutout";
            const string hair = "Az/StandardHair";
            return new List<Recipe>
            {
                Az("衣料", "日常", cloth, 0, .40f),
                Az("衣料", "哑光", cloth, 0, .22f),
                Az("衣料", "柔亮", cloth, 0, .58f),
                Az("衣料", "强高光", cloth, 0, .72f),
                Az("金属", "标准", item, 1, .50f),
                Az("金属", "磨砂", item, 1, .32f),
                Az("金属", "亮面", item, 1, .65f),
                Az("金属", "抛光", item, 1, .82f),
                Az("头发", "自然", hair, 0, .50f),
                Az("头发", "柔哑", hair, 0, .32f),
                Az("头发", "低光", hair, 0, .43f),
                Az("头发", "亮泽", hair, 0, .60f),
                Pantyhose(false),
                Pantyhose(true),
                new Recipe
                {
                    Name = "AZ 真实阴影", Category = "阴影", Shader = "",
                    Edits =
                    {
                        Float("ShadowIntensity", 1), Float("ShadowReceiveControl", 1),
                        Float("ShadowDarkControl", 1), Float("ShadowCookieControl", 1)
                    }
                }
            };
        }

        private static Edit Float(string name, float value) =>
            new Edit { Name = name, Kind = ValueKind.Float, Op = Mode.Set, Values = new[] { value } };

        private static Recipe Az(string category, string finish, string shader, float metallic, float gloss) =>
            new Recipe
            {
                Name = category + " · " + finish, Category = category, Shader = shader,
                Edits = { Float("Metallic", metallic), Float("Glossiness", gloss) }
            };

        private static Recipe Pantyhose(bool white)
        {
            Edit Tint(string name) => new Edit
            {
                Name = name, Kind = ValueKind.Color, Op = Mode.Set,
                Values = white ? new[] { .720f, .735f, .750f, 1f } : new[] { .028f, .030f, .035f, 1f }
            };

            // 浓淡由底图的 Alpha 决定。仅在另选浓淡时才切换 BaseMap 和 KKSMainTexture。
            return new Recipe
            {
                Name = white ? "青源 · 柔白" : "青源 · 中性黑", Category = "袜子", Shader = "QY/Pantyhose KKS",
                Edits =
                {
                    Tint("BaseColor"), Tint("Back_Color"), Tint("Frabic_Color"),
                    new Edit { Name = "Specular_Color", Kind = ValueKind.Color, Op = Mode.Set,
                        Values = new[] { .035f, .035f, .035f, 1f } },
                    Float("Smoothness", .61f), Float("Anisotropy", .65f),
                    Float("Thickness", .22f), Float("BaseMapAlpha", .32f),
                    Float("BumpMapPower", white ? .30f : .40f), Float("Use_Thread_Map", 1),
                    Float("Thread_Normal_Strength", white ? .14f : .12f),
                    Float("Thread_AO_Strength", white ? .04f : .08f),
                    Float("Thread_Smoothness_Strength", white ? .035f : .04f),
                    Float("FuzzStrength", .001f), Float("FuzzMapUVScale", .1f),
                    Float("Blend_Power", 0), Float("Ambient_Occlusion_Min", .65f), Float("Ambient_Occlusion_Max", 1)
                }
            };
        }

        public static List<Recipe> Load(string directory, out string warning)
        {
            var recipes = new List<Recipe>();
            var errors = new List<string>();
            try
            {
                string root = LibraryRoot(directory);
                var files = Directory.GetFiles(root, "*.json");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                var names = new HashSet<string>(StringComparer.Ordinal);
                var unassigned = new List<Recipe>();
                foreach (string path in files)
                {
                    if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        var recipe = LibraryJson.Decode(ReadDocument(path), root);
                        // 面板按 Name 选中。先保留 Save 生成的原名和副本编号，再为外部同名文件分配空号。
                        string display = SavedName(path, recipe.Name);
                        if (display != null && names.Add(display)) recipe.Name = display;
                        else unassigned.Add(recipe);
                        recipes.Add(recipe);
                    }
                    catch (Exception ex) when (IsFileError(ex) || ex is InvalidDataException || ex is JsonException || ex is OverflowException)
                    {
                        errors.Add(Path.GetFileName(path) + "：" + Describe(ex));
                    }
                }
                foreach (var recipe in unassigned)
                {
                    string name = recipe.Name;
                    for (int index = 2; !names.Add(recipe.Name); index++) recipe.Name = $"{name} ({index})";
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                errors.Add("无法打开预设库，请检查目录和访问权限。" + ex.Message);
            }
            warning = string.Join(Environment.NewLine, errors);
            return recipes;
        }

        private static string SavedName(string path, string name)
        {
            string file = Path.GetFileNameWithoutExtension(path);
            string stem = SafeStem(name);
            if (string.Equals(file, stem, StringComparison.OrdinalIgnoreCase)) return name;
            if (!file.StartsWith(stem + " (", StringComparison.OrdinalIgnoreCase) || !file.EndsWith(")", StringComparison.Ordinal))
                return null;
            string suffix = file.Substring(stem.Length);
            return int.TryParse(suffix.Substring(2, suffix.Length - 3), out int index) && index >= 2 && suffix == $" ({index})"
                ? name + suffix : null;
        }

        private static string LibraryRoot(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("请指定预设库目录。");
            return Directory.CreateDirectory(directory).FullName;
        }

        private static bool IsFileError(Exception ex) => ex is IOException || ex is UnauthorizedAccessException ||
            ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException;

        private static string Describe(Exception ex)
        {
            if (ex is DecoderFallbackException) return "编码有误，请将文件另存为 UTF-8。";
            if (ex is JsonReaderException syntax) return $"JSON 格式有误，请检查第 {syntax.LineNumber} 行第 {syntax.LinePosition} 列。";
            if (ex is JsonException || ex is OverflowException) return "请检查 JSON 格式和数值范围。";
            if (ex is InvalidDataException) return ex.Message;
            return "读取失败，请检查文件及访问权限。" + ex.Message;
        }

        private static string ReadDocument(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("请放入预设文件本身，不能使用链接。");
            using (var reader = new BinaryReader(File.OpenRead(path)))
            {
                if (reader.BaseStream.Length > MaxBytes) throw new InvalidDataException("单份预设不能超过 1 MB。");
                byte[] data = reader.ReadBytes((int)reader.BaseStream.Length);
                int start = data.Length >= 3 && data[0] == 0xef && data[1] == 0xbb && data[2] == 0xbf ? 3 : 0;
                return Utf8.GetString(data, start, data.Length - start);
            }
        }

        public static string Save(string directory, Recipe recipe)
        {
            try
            {
                string root = LibraryRoot(directory);
                byte[] data = Utf8.GetBytes(LibraryJson.Encode(recipe, root));
                if (data.Length > MaxBytes) throw new InvalidDataException("单份预设不能超过 1 MB，请拆分保存。");
                string stem = SafeStem(recipe.Name);
                string temp = Path.Combine(root, Path.GetRandomFileName() + ".tmp");
                // 同目录完整写入后才发布，刷新列表时看不到半份 JSON。
                var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                try
                {
                    using (stream) stream.Write(data, 0, data.Length);
                    for (int index = 1; ; index++)
                    {
                        string name = index == 1 ? stem : $"{stem} ({index})";
                        string path = Path.Combine(root, name + ".json");
                        try
                        {
                            File.Move(temp, path);
                            return path;
                        }
                        catch (IOException) when (File.Exists(path) || Directory.Exists(path)) { }
                    }
                }
                catch
                {
                    File.Delete(temp);
                    throw;
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                throw new IOException("保存预设失败，请检查目录、文件名和写入权限。" + ex.Message, ex);
            }
        }

        private static string SafeStem(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string stem = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd(' ', '.');
            if (stem.Length == 0) return "预设";
            return LibraryJson.IsDeviceName(stem) ? "_" + stem : stem;
        }
    }
}
