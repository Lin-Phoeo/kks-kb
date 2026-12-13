using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Smt.Presets
{
    public sealed partial class Plugin
    {
        Texture2D Thumbnail(Recipe recipe)
        {
            string stem;
            switch (recipe.Category)
            {
                case "衣料": stem = "cloth"; break;
                case "金属": stem = "metal"; break;
                case "头发": stem = "hair"; break;
                case "袜子": stem = (recipe.Name.Contains("柔白") ? "white-" : "black-") + DensityKey(density); break;
                default: return null;
            }
            var gloss = recipe.Edits.FirstOrDefault(e => e.Name == "Glossiness" || e.Name == "Smoothness");
            if (gloss == null) return null;
            string file = "0-" + stem + "-" + Mathf.RoundToInt(gloss.Values[0] * 100) + ".png";
            if (thumbs.TryGetValue(file, out var image)) return image;
            string path = Path.Combine(folder, "Swatches", file);
            if (File.Exists(path))
            {
                image = new Texture2D(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave };
                if (!image.LoadImage(File.ReadAllBytes(path), true)) { Destroy(image); image = null; }
            }
            return thumbs[file] = image;
        }

        void DrawRecipes()
        {
            for (int i=0; i<Categories.Length; i++)
            {
                var name = Categories[i];
                if (Button(R(308+65*i,114,60), name, category==name)) { category = name; shelf = 0; }
            }
            if (Check(R(710,114,87),addMode,"叠加")) addMode = !addMode;
            if (shaderName.StartsWith("Az/",StringComparison.Ordinal) && Check(R(800,114,155),shadows,"真实阴影  1.0"))
            { shadows = !shadows; ApplyShadows(shadows); }
            var recipes = category == "我的" ? personal : stock.Where(r=>r.Category==category).ToList();
            if (recipes.Count == 0)
            {
                Label(R(310,157,410,44),"勾选要保留的参数，另存为你的第一份预设",Dim);
                if (Button(R(798,163,151),"从当前材质提取")) Extract();
            }
            if (recipes.Count > 4)
            {
                if (Button(R(308,155,29,53),"‹",enable:shelf>0)) shelf--;
                if (Button(R(924,155,29,53),"›",enable:shelf*4+4<recipes.Count)) shelf++;
            }
            for (int i=0; i<4 && i+shelf*4<recipes.Count; i++)
            {
                Recipe rec = recipes[i+shelf*4];
                int w = recipes.Count>4 ? 145 : 163;
                float x = (recipes.Count>4 ? 341 : 308)+w*i;
                var area = R(x,153,w-6,60);
                bool on = chosen == rec.Name, over = area.Contains(Event.current.mousePosition);
                Fill(area,on ? Active : over ? Line : Tile);
                if (on) Fill(R(x,211,w-6,2),Mint);
                var thumb = category=="我的" ? null : Thumbnail(rec);
                if (thumb) GUI.DrawTexture(R(x+4,157,52,52),thumb,ScaleMode.ScaleToFit);
                int indent = thumb ? 62 : 8;
                var gloss = rec.Edits.FirstOrDefault(e=>e.Kind==ValueKind.Float && (e.Name=="Glossiness" || e.Name=="Smoothness"));
                Label(R(x+indent,158,w-indent-10,26),category=="我的" ? rec.Name : rec.Name.Split('·').Last().Trim(),on?Mint:Text);
                Label(R(x+indent,182,w-indent-10,23),gloss==null || category=="我的" ? rec.Edits.Count+" 项参数" : gloss.Values[0].ToString("0.00"),on?Mint:Dim,small);
                if (over) hovered = rec.Name+"   "+rec.Shader+(rec.Shader!="" && rec.Shader!=shaderName ? "   ·   需先切换着色器" : "");
                if (GUI.Button(area,GUIContent.none,GUIStyle.none)) ApplyRecipe(rec);
            }
            if (category=="袜子" && shaderName=="QY/Pantyhose KKS")
            {
                Label(R(641,151,300,24),"底图浓淡",Dim,small);
                string[] levels = { "", "薄", "均衡", "浓" };
                for (int i=0;i<levels.Length;i++)
                    if (Button(R(641+i*78,180,72,29),i==0?"保留":levels[i],density==levels[i])) AddDensity(levels[i]);
            }
            if (category=="阴影") Label(R(487,158,455,45),"仅调当前材质支持的阴影参数，保留颜色和贴图",Dim);
        }

        void DrawRows()
        {
            bool map = sample.HasProperty("_MetallicGlossMap") && sample.GetTexture("_MetallicGlossMap");
            Label(R(310,220,197),"参数  /  "+rows.Count(r=>r.Selected)+" 项",Dim,small);
            Label(R(511,220,99),shaderOverride != null ? "换后起点" : "当前值",Dim,small);
            Label(R(620,220,60),"操作",Dim,small);
            Label(R(696,220,248),map?"目标值    ·    金属 / 光滑为贴图倍率":"目标值",map?Warn:Dim,small);
            var visibleRows = rows.Where(r => propQuery.Length==0 ? advanced || r.Rank < 1000 || r.Selected : Contains(r.Label,propQuery) || Contains(r.Description,propQuery)).ToList();
            rightScroll = GUI.BeginScrollView(R(307,251,648,240),rightScroll,R(0,0,627,visibleRows.Count*48));
            try
            {
                for (int i=0; i<visibleRows.Count; i++)
                {
                    int y=48*i;
                    if (y+48 < rightScroll.y || y > rightScroll.y+240) continue;
                    DrawRow(visibleRows[i],y);
                }
            }
            finally { GUI.EndScrollView(); }
            if (visibleRows.Count==0) Label(R(323,295,570),"没有匹配的参数，换个关键词试试",Dim);
            if (Button(R(307,501,91), advanced?"常用参数":"全部参数",advanced)) { advanced=!advanced; propQuery=""; rightScroll=Vector2.zero; }
            var term = InputBox(R(404,501,145),propQuery,"prop","搜索参数 / 原名");
            if (term!=propQuery) { propQuery=term; rightScroll=Vector2.zero; }
            if (Button(R(554,501,29),"×")) { propQuery=""; rightScroll=Vector2.zero; }
            if (Button(R(590,501,94),"提取当前",hint:"读取已勾选项的原值，未勾选时提取常用数值")) Extract();
            if (Button(R(690,501,126),"另存为预设", enable:rows.Any(r=>r.Selected) && !invalid)) StartSave(false);
            if (Button(R(822,501,131),"加入搭配",enable:preview.Active && !pending && (rows.Any(r=>r.Selected) || shaderOverride!=null)))
            { staged.Clear(); staged.AddRange(plan); ResetEdits(); info="已加入 "+staged.Count+" 组，可继续选择其他部位"; }
        }
        void DrawRow(PropertyRow row, int y)
        {
            var e = row.Draft;
            string id = e.Kind+"/"+e.Name;
            var area = R(0,y,625,47);
            if (area.Contains(Event.current.mousePosition))
            {
                Fill(area,Tile);
                hovered = row.Description+"  ·  "+row.Current + (row.Selected && e.Kind == ValueKind.Float ? "  →  "+row.Result():"") +
                    (string.IsNullOrEmpty(row.Default)?"":"  ·  默认 "+row.Default);
            }
            Fill(R(0,y,625,1),Line);
            if (Check(R(4,y,193,46),row.Selected)) { row.Selected=!row.Selected; Changed(); }
            Label(R(29,y+3,165,23),row.Label,row.Selected ? Mint : Text);
            Label(R(29,y+24,165,19),row.Description,Dim,small);
            if (e.Kind == ValueKind.Color) Fill(R(203,y+18,12,12),new Color(e.Values[0],e.Values[1],e.Values[2]));
            Label(R(e.Kind==ValueKind.Color?220:203,y,e.Kind==ValueKind.Color?83:100,46),row.Current,Dim,small);
            if (e.Kind == ValueKind.Float)
            {
                if (Button(R(310,y+9,62,29),Modes[(int)e.Op],row.Selected,hint:"切换设为、加减、乘以"))
                {
                    e.Op=(Mode)(((int)e.Op+1)%3);
                    SetNumber(row,e.Op==Mode.Set ? row.Low : e.Op==Mode.Add ? 0f : 1f);
                }
                float lo=e.Op==Mode.Add ? row.Min-row.Max : e.Op==Mode.Multiply ? 0 : row.Min;
                float hi=e.Op==Mode.Add ? row.Max-row.Min : e.Op==Mode.Multiply ? 2 : row.Max;
                float old = Mathf.Clamp(e.Values[0],lo,hi);
                var slider = R(388,y+11,140,24);
                float next = GUI.HorizontalSlider(slider,old,lo,hi);
                if (next != old) SetNumber(row,(float)Math.Round(next,3));
                NumberBox(row,R(539,y+9,82,29),id,0);
            }
            else if (e.Kind == ValueKind.Texture)
            {
                Label(R(310,y,66,46),"替换",Dim,small);
                string file=InputBox(R(385,y+9,236,29),e.File,id,"预设目录中的 PNG / JPG");
                if (file != e.File) { e.File=file; row.Selected=file.Length!=0; Changed(); }
            }
            else if (e.Kind == ValueKind.Keyword)
            {
                if (Button(R(388,y+9,106,29),e.Values[0]==0?"关闭":"开启",e.Values[0]!=0)) SetNumber(row,1-e.Values[0]);
            }
            else
            {
                string channels = e.Kind==ValueKind.Color ? "RGBA" : e.Values.Length==4 ? "XYZW" : "XY";
                float width = 315f/e.Values.Length;
                for (int i=0;i<e.Values.Length;i++)
                {
                    Label(R(310+i*width,y+1,width-4,16),e.Kind==ValueKind.Queue?"整数":channels[i].ToString(),Dim,small);
                    NumberBox(row,R(310+i*width,y+18,width-4,27),id+i,i);
                }
            }
        }
        void SetNumber(PropertyRow row,float value)
        {
            row.Draft.Values[0]=value; row.Fields[0]=Num(value); row.Invalid=false; row.Selected=true; Changed();
        }
        void NumberBox(PropertyRow row,Rect r,string id,int i)
        {
            if (r.Contains(Event.current.mousePosition)) hovered = row.Description+"  ·  "+row.Fields[i];
            string value = InputBox(r,row.Fields[i],id,bad:row.Invalid && row.Selected,style:numericField);
            if (row.Fields[i]==value) return;
            row.Fields[i]=value;
            row.Selected=true;
            row.Invalid=false;
            for (int j=0;j<row.Fields.Length;j++)
                if (j == i) { if (Parse(row.Fields[j],out float f)) row.Draft.Values[j]=f; else row.Invalid=true; }
                else if (!Parse(row.Fields[j],out _)) row.Invalid=true;
            Changed();
        }
    }
}
