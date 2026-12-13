using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Smt.Presets
{
    public sealed partial class Plugin
    {
        void Dismiss()
        {
            shaderPicker = saveBox = lookBox = false;
            proposed = null; menuScroll = Vector2.zero;
        }
        void CancelEdits()
        {
            staged.Clear(); Dismiss(); ResetEdits(); info = "已取消预览，恢复原材质";
        }
        void StartSave(bool look)
        {
            Dismiss(); lookSave = look; saveBox = true;
            saveName = look ? (plan.FirstOrDefault()?.Target.Owner ?? "") + " · 搭配" :
                chosen.Length > 0 ? chosen : first.Part + " · " + first.Name;
            focusAfter = "save";
        }
        void Extract()
        {
            var keys = rows.Where(r => r.Selected).Select(r => (r.Draft.Name, r.Draft.Kind)).ToList();
            ResetEdits();
            foreach (var r in rows)
                r.Selected = r.Draft.Kind != ValueKind.Texture && (keys.Count == 0 ? r.Rank < 1000 && r.Draft.Kind != ValueKind.Queue : keys.Contains((r.Draft.Name, r.Draft.Kind)));
            info = "已提取首组当前值，贴图保留原引用。调整勾选后点另存为预设";
        }
        void SaveDraft()
        {
            string name = saveName.Trim();
            var file = lookSave ? Outfits.Save(folder,name,plan) : Library.Save(folder,new Recipe
                { Name = name, Category = "我的", Shader = shaderName, Edits = Edits() });
            Dismiss(); LoadLibrary();
            if (!lookSave) { category = "我的"; shelf = Math.Max(0,personal.FindIndex(x => x.Name==name)/4); }
            info = "已保存  " + Path.GetFileName(file);
        }
        void LoadLook(string path)
        {
            var match = Outfits.Load(folder,path,targets,out var details);
            if (match.Count == 0) { error = details; return; }
            Dismiss(); staged.Clear(); staged.AddRange(match);
            ResetEdits(); summary = details; info = details;
        }
        void DrawShelf()
        {
            Label(R(315,113,520,32),proposed != null ? "此预设需要更换着色器" : saveBox ? lookSave ? "保存整套搭配" : "另存为我的预设" : shaderPicker ? "选择目标着色器" : "我的搭配",Text,heading);
            if (Button(R(866,113,84),"返回")) { Dismiss(); return; }
            if (proposed != null)
            {
                var recipe = proposed;
                Label(R(315,182,622),recipe.Name, Mint,heading);
                Label(R(315,228,622),first.Shader+"  →  "+recipe.Shader,Text);
                Label(R(315,270,622),"更换会重新初始化着色器参数，部分贴图可能改变。默认保留当前渲染队列。",Warn);
                bool available = shaders.Contains(recipe.Shader);
                if (Button(R(315,330,240,40),available?"更换并预览":"未加载该着色器",enable:available,main:available))
                { Dismiss(); ResetEdits(recipe.Shader); ApplyRecipe(recipe); }
                return;
            }
            if (saveBox)
            {
                saveName = InputBox(R(315,165,435,36),saveName,"save","输入名称");
                if (Button(R(762,165,185,36),"保存副本",enable:!string.IsNullOrWhiteSpace(saveName) && !pending && !invalid,main:true)) { SaveDraft(); return; }
                Label(R(315,227,620),lookSave ? "按原着色器、部位槽和材质名匹配。同一套搭配取自一个角色或物件。" : "保存已勾选参数和运算方式，同名文件自动编号。",Dim);
                Label(R(315,266,620),lookSave ? string.Join("、",plan.Select(c=>c.Target.Part+" / "+c.Target.Name)) : string.Join("、",rows.Where(r=>r.Selected).Select(r=>r.Label)),Text);
                return;
            }
            if (shaderPicker)
            {
                shaderQuery = InputBox(R(315,159,630),shaderQuery,"shader","按名称搜索，比如 Az/、QY/、Hair");
                Label(R(315,194,630),"更换时可能重设参数和贴图，预览后点应用生效。",Warn,small);
                var matches = shaders.Where(s=>Contains(s,shaderQuery)).OrderByDescending(s=>stock.Any(r=>r.Shader==s)).ToArray();
                menuScroll = GUI.BeginScrollView(R(315,231,632,295),menuScroll,R(0,0,608,matches.Length*36));
                try
                {
                    for (int i=0; i<matches.Length; i++)
                        if (i*36>=menuScroll.y-36 && i*36<=menuScroll.y+295 && Button(R(0,i*36,606,32),matches[i],matches[i]==shaderName))
                        { Dismiss(); ResetEdits(matches[i]); break; }
                }
                finally { GUI.EndScrollView(); }
                return;
            }
            if (Button(R(315,158,169),"保存这套搭配",enable:plan.Count>0 && !invalid && !pending)) { StartSave(true); return; }
            if (Button(R(494,158,126),"清空搭配",enable:staged.Count>0)) { CancelEdits(); return; }
            Label(R(635,158,311),$"已加入 {staged.Count} 组  ·  本次拟应用 {plan.Count} 组",Mint);
            Label(R(315,201,290),"已加入的材质",Dim);
            Label(R(640,201,292),"读取搭配并预览",Dim);
            menuScroll = GUI.BeginScrollView(R(314,237,635,287),menuScroll,R(0,0,612,Math.Max(staged.Count,looks.Length)*40));
            try
            {
                for (int i=0;i<staged.Count;i++)
                {
                    var t = staged[i].Target;
                    Label(R(0,i*40,245,34),t.Part+" / "+t.Name,Text);
                    if (Button(R(252,i*40,52,34),"移出")) { staged.RemoveAt(i); Changed(); break; }
                }
                if (staged.Count==0) Label(R(0,0,300),"调好一组参数后，点“加入搭配”",Dim,small);
                if (looks.Length==0) Label(R(326,0,282),"还没有保存过搭配",Dim,small);
                for (int i=0;i<looks.Length;i++)
                    if (Button(R(326,i*40,282,34),Path.GetFileNameWithoutExtension(looks[i]))) { LoadLook(looks[i]); break; }
            }
            finally { GUI.EndScrollView(); }
        }
        void DrawCompare(Rect r)
        {
            var evt = Event.current;
            int id = GUIUtility.GetControlID(97518,FocusType.Passive,r);
            if (evt.type==EventType.MouseDown && evt.button==0 && r.Contains(evt.mousePosition) && preview.Active)
            { GUIUtility.hotControl=id; compare=true; preview.Clear(); evt.Use(); }
            if (GUIUtility.hotControl==id && evt.rawType==EventType.MouseUp)
            { GUIUtility.hotControl=0; compare=false; pending=true; evt.Use(); }
            Fill(r,compare?Active:Tile);
            Label(r,collapsed?"对比":compare?"原始效果":"按住看原效果",compare?Mint:preview.Active?Text:Dim,button);
        }
        void Footer()
        {
            bool ready = preview.Active && !invalid && !pending && !compare;
            var selected = rows.FirstOrDefault(r=>r.Selected);
            string main = selected != null && selected.Draft.Kind==ValueKind.Float ? selected.Label+"   "+selected.Current+"  →  "+selected.Result() :
                plan.Count > 0 ? $"{plan.Count} 组材质  ·  {plan.Sum(p=>p.Target.Surfaces.Count)} 个槽位" : first?.Name ?? "未选中材质";
            Label(R(20,549,505,31),main,Text,heading);
            string notice = error.Length>0 ? error : hovered ?? (info.Length>0 ? info :
                $"{plan.Count} 组待应用  ·  {plan.Sum(p=>p.Edits.Count)} 项修改  ·  {plan.Sum(p=>p.Target.Hidden)} 个隐藏槽");
            Label(R(20,580,506,33),notice,error.Length>0?Warn:Dim,small);
            if (Button(R(533,562,85,40),"撤销上次",enable:history.CanUndo && !pending && !compare)) { ApplyPlan(true); return; }
            if (Button(R(625,562,68,40),"取消",enable:plan.Count>0 || invalid || shaderOverride!=null)) { CancelEdits(); return; }
            DrawCompare(R(700,562,129,40));
            if (Button(R(836,562,132,40),plan.Count>0 ? $"应用 {plan.Count} 组" : "应用到所选",enable:ready,main:true)) ApplyPlan(false);
        }
    }
}
