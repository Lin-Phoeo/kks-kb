using System;
using System.Collections.Generic;
using System.Linq;
using KK_Plugins.MaterialEditor;
using UnityEngine;
using ObjectType = KK_Plugins.MaterialEditor.MaterialEditorCharaController.ObjectType;

namespace Smt.Presets
{
    public sealed class Surface
    {
        public Renderer Renderer;
        public int Index;
        public Material Material;
        public bool Hidden;
    }

    public sealed class Target
    {
        public string Key, Owner, Part, Name, Shader, Conflict;
        public int Id, Slot, Coordinate;
        public ObjectType Kind;
        public GameObject Root;
        public ChaControl Character;
        public readonly List<Surface> Surfaces = new List<Surface>();
        public Material First => Surfaces[0].Material;
        public bool IsItem => Kind == ObjectType.Unknown;
        public bool Blocked => !string.IsNullOrEmpty(Conflict);
        public int Hidden => Surfaces.Count(s => s.Hidden);
    }

    public enum Mode { Set, Add, Multiply }
    public enum ValueKind { Float, Color, Texture, Vector, Keyword, Queue, Offset, Scale }

    public sealed class Edit
    {
        public string Name;
        public ValueKind Kind;
        public Mode Op;
        public float[] Values;
        public string File;
        internal byte[] TextureData;
        internal string TextureDataFile;
        public Edit Copy() => new Edit { Name = Name, Kind = Kind, Op = Op, File = File, Values = Values?.ToArray(),
            TextureData = TextureData?.ToArray(), TextureDataFile = TextureDataFile };
        public float Evaluate(float value) => Op == Mode.Add ? value + Values[0] : Op == Mode.Multiply ? value * Values[0] : Values[0];
    }

    public sealed class Recipe
    {
        public string Name, Category, Shader;
        public List<Edit> Edits = new List<Edit>();
        public Recipe Copy() => new Recipe { Name = Name, Category = Category, Shader = Shader, Edits = Edits.Select(e => e.Copy()).ToList() };
    }

    public sealed class Change
    {
        public Target Target;
        public string NewShader;
        public bool KeepQueue = true;
        public List<Edit> Edits = new List<Edit>();
    }
}
