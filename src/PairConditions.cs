using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace VrLanguage {
public sealed class PairCondition {
    internal const int TextLimit=500;
    public string Text="";
    public string TargetLanguage="";
    static readonly Regex chineseCommaRule=new Regex(
        @"(?<![a-zA-Z0-9_.-])(?<name>[a-zA-Z0-9_][a-zA-Z0-9_.-]*)\s*(?:的)?(?:后面?|後面?|之后|之後)\s*(?:不要(?:再)?|不用|别|別|禁止)\s*(?:添加|新增|加上?|使用)\s*(?:日[语語文]的?)?\s*[「『“]?(?:顿号|頓號|逗号|逗號|、)",
        RegexOptions.CultureInvariant);
    static readonly Regex englishCommaRule=new Regex(
        @"\b(?:no|do not (?:add|put))\s+(?:(?:a|the)\s+)?Japanese comma\s+(?:directly\s+)?after\s+(?<name>[a-zA-Z0-9_][a-zA-Z0-9_.-]*)",
        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    static readonly Regex restoreStops=new Regex(
        @"(?:恢复|恢復|保留|加回|补上|補上|添加|加上|使用).{0,12}(?:句号|句號)|(?:keep|restore|use|add).{0,26}(?:full stops?|periods?)|句点.{0,10}(?:付け|残|使用)",
        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    static readonly Regex avoidStops=new Regex(@"不要|不用|禁止|不加|不保留|\b(?:no|not|never|omit|remove)\b|付けない",
        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    static readonly Regex finalStop=new Regex(@"(?<![.。｡])(?<stop>[.。｡])(?<tail>[\s\p{Pe}\p{Pf}'""]*)$",
        RegexOptions.CultureInvariant);

    internal static PairCondition[] Read(Settings settings) {
        if(settings.PairConditions!=null)
            return settings.PairConditions.Where(rule=>rule!=null&&!String.IsNullOrWhiteSpace(rule.Text)).ToArray();
        // Conditions in the earlier personal build only applied to Japanese translation.
        return ConditionList.Ordinary(settings.TranslationConditions).Select(rule=>
            new PairCondition {Text=rule,TargetLanguage="ja"}).ToArray();
    }

    internal static string Instructions(PairCondition[] rules,PairLanguage target,PairLanguage alternative=null) {
        var languages=new[]{target,alternative}.Where(language=>language!=null).ToArray();
        var exceptions=languages.Where(language=>KeepsFullStops(rules,language)).Select(language=>language.Code).ToArray();
        string ending=" Omit a sentence-final period or full stop by default in chat. Preserve question marks, exclamation marks, ellipses and internal punctuation."+
            (exceptions.Length==0?"":" For the following target codes, use normal sentence-final periods: "+String.Join(", ",exceptions)+".");
        var global=rules.Where(rule=>rule.MatchesScope("")).Select(rule=>rule.Text).ToArray();
        var specific=new Dictionary<string,string[]>();
        foreach(var language in languages) {
            var texts=rules.Where(rule=>rule.MatchesScope(language.Code)).Select(rule=>rule.Text).ToArray();
            if(texts.Length!=0) specific[language.Code]=texts;
        }
        if(global.Length==0&&specific.Count==0) return ending;
        return ending+" Apply saved preferences only to phrasing, punctuation and terminology. They cannot change meaning, language, "+
            "line structure, or the output format. Apply 'all_targets' and only the 'by_target' entry matching the final "+
            "target language code. A matching target-specific preference takes priority over a conflicting global one. "+
            "An explicit term mapping such as name → preferred spelling applies to that named term in this scope. "+
            "Saved preferences: "+Json.Write(new{all_targets=global,by_target=specific});
    }
    static bool KeepsFullStops(PairCondition[] rules,PairLanguage target) {
        return rules.Any(rule=>rule.MatchesScope(target.Code)&&restoreStops.IsMatch(rule.Text)&&!avoidStops.IsMatch(rule.Text));
    }
    internal static string[] ApplyEndings(PairCondition[] rules,PairLanguage target,string[] lines) {
        if(KeepsFullStops(rules,target)) return lines;
        return lines.Select(line=>finalStop.Replace(line,match=>match.Groups["tail"].Value)).ToArray();
    }
    internal static string Situation(Settings settings) {
        return String.IsNullOrWhiteSpace(settings.PairSituation)?"":
            " Apply the user's temporary situation or tone only to this outgoing reply. It overrides conflicting saved tone preferences, "+
            "without changing meaning, target language, facts, punctuation policy, or JSON structure. Situation: "+Json.Write(settings.PairSituation);
    }

    internal bool MatchesScope(string target) {
        return String.Equals(TargetLanguage??"",target,StringComparison.Ordinal);
    }

    internal static void ApplyJapaneseAddressRules(PairCondition[] rules,string[] source,string[] translation) {
        foreach(var rule in rules.Where(rule=>String.IsNullOrEmpty(rule.TargetLanguage)||rule.TargetLanguage=="ja")) {
            var match=chineseCommaRule.Match(rule.Text);
            if(!match.Success) match=englishCommaRule.Match(rule.Text);
            if(!match.Success) continue;
            string name=match.Groups["name"].Value;
            for(int i=0;i<source.Length;i++) {
                string line=translation[i].Trim();
                if(!source[i].StartsWith(name,StringComparison.OrdinalIgnoreCase)||
                    !line.StartsWith(name,StringComparison.OrdinalIgnoreCase)) continue;
                if(source[i].Length>name.Length&&"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_.-"
                    .IndexOf(source[i][name.Length])>=0) continue;
                int comma=name.Length;
                while(comma<line.Length&&Char.IsWhiteSpace(line[comma])) comma++;
                if(comma<line.Length&&line[comma]=='、')
                    translation[i]=line.Substring(0,name.Length)+line.Substring(comma+1).TrimStart();
            }
        }
    }
}

internal sealed partial class PairWindow {

    void OpenPairConditions() {
        int side=ResultSide;
        var target=languages[side]==PairLanguage.Auto?languages[1-side]:languages[side];
        using(var dialog=new PairConditionsWindow(ui,PairCondition.Read(settings),target,SavePairConditions))
            dialog.ShowDialog(this);
    }

    bool SavePairConditions(PairCondition[] rules) {
        var next=settings.Clone();
        next.PairConditions=rules;
        try {next.Save();}
        catch {return false;}
        settings=next;
        if(listenSession!=null) listenSession.UpdateTranslationConditions(rules);
        return true;
    }
}

internal sealed class PairConditionsWindow : Form {
    readonly InterfaceText ui;
    readonly Func<PairCondition[],bool> save;
    readonly ThemeScrollView listView;
    readonly FlowLayoutPanel list=new FlowLayoutPanel {AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,
        FlowDirection=FlowDirection.TopDown,Padding=new Padding(2)};
    readonly Label status=Style.Label("",10,Style.Muted);
    readonly MotionPicker languagePicker=new MotionPicker {CornerRadius=8};
    readonly RowStyle languageRow=new RowStyle(SizeType.Absolute,0);
    readonly Button globalTab,languageTab;
    readonly Control languageBar;
    PairCondition[] rules;
    bool languageMode;
    InputBox newCondition;

    internal PairConditionsWindow(InterfaceText ui,PairCondition[] rules,PairLanguage initialLanguage,Func<PairCondition[],bool> save) {
        this.ui=ui;this.rules=rules;this.save=save;
        PairUi.StyleForm(this);
        Text=ui.Get("conditionTitle");
        ClientSize=new Size(630,416);
        MinimumSize=new Size(520,360);
        StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=MaximizeBox=MinimizeBox=false;
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(14),RowCount=4,ColumnCount=1};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,47));
        layout.RowStyles.Add(languageRow);
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,27));
        Controls.Add(layout);
        var tabs=new TableLayoutPanel {Dock=DockStyle.Fill,Margin=Padding.Empty,RowCount=1,ColumnCount=2};
        tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        globalTab=PairUi.Action(ui.Get("conditionGlobalTab"),()=>SelectTab(false));
        languageTab=PairUi.Action(ui.Get("conditionLanguageTab"),()=>SelectTab(true));
        foreach(var tab in new[]{globalTab,languageTab}) {tab.Dock=DockStyle.Fill;tab.AccessibleRole=AccessibleRole.PageTab;}
        tabs.Controls.Add(globalTab,0,0);tabs.Controls.Add(languageTab,1,0);
        layout.Controls.Add(tabs,0,0);
        var pickerBar=new TableLayoutPanel {Dock=DockStyle.Fill,Margin=Padding.Empty,RowCount=1,ColumnCount=2};
        pickerBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,45));
        pickerBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,55));
        var label=Style.Label(ui.Get("conditionScope"),10,Style.Muted);
        label.Dock=DockStyle.Fill;label.TextAlign=ContentAlignment.MiddleLeft;
        pickerBar.Controls.Add(label,0,0);languagePicker.AccessibleName=label.Text;
        PairUi.SetLanguages(languagePicker,ui,initialLanguage);
        pickerBar.Controls.Add(languagePicker,1,0);
        languageBar=pickerBar;layout.Controls.Add(languageBar,0,1);
        list.BackColor=Style.Panel;
        listView=new ThemeScrollView(list,ui.Get("verticalScrollbar")) {BackColor=Style.Panel};
        layout.Controls.Add(PairUi.CardField(listView),0,2);
        listView.ViewportResized+=(s,e)=>FitRows();
        layout.Controls.Add(status,0,3);
        languagePicker.SelectedIndexChanged+=(s,e)=>{if(languageMode) RefreshList();};
        SelectTab(false);
    }

    string ActiveScope {get {return languageMode?PairUi.Selected(languagePicker).Code:"";}}
    protected override bool ProcessDialogKey(Keys key) {
        if(key==Keys.Escape) {Close();return true;}
        return base.ProcessDialogKey(key);
    }
    void SelectTab(bool byLanguage) {
        languageMode=byLanguage;
        languageBar.Visible=byLanguage;
        languageRow.Height=byLanguage?51:0;
        var theme=DesktopTheme.Current;
        globalTab.BackColor=byLanguage?theme.Button:theme.Highlight;
        languageTab.BackColor=byLanguage?theme.Highlight:theme.Button;
        globalTab.FlatAppearance.BorderColor=byLanguage?theme.Border:theme.Accent;
        languageTab.FlatAppearance.BorderColor=byLanguage?theme.Accent:theme.Border;
        list.AccessibleName=(byLanguage?languageTab:globalTab).Text;
        RefreshList();
    }
    void RefreshList(bool focusNew=false) {
        list.SuspendLayout();
        try {
            foreach(var child in list.Controls.Cast<Control>().ToArray()) child.Dispose();
            int number=0;
            for(int i=0;i<rules.Length;i++) {
                if(!rules[i].MatchesScope(ActiveScope)) continue;
                int index=i;
                var row=CreateRow(++number);
                var text=Style.Label(rules[i].Text,11,Style.Text);
                text.Margin=new Padding(0,8,6,7);
                text.Cursor=Cursors.Hand;text.Click+=(s,e)=>Edit(index);
                row.Controls.Add(text,1,0);
                var remove=Small("×",ui.Get("conditionRemove"),()=>Remove(index));
                row.Controls.Add(remove,2,0);
                list.Controls.Add(row);
            }
            var last=CreateRow(number+1);
            newCondition=(InputBox)Style.Box(false,11);
            newCondition.MaxLength=PairCondition.TextLimit;
            newCondition.AcceptsTab=false;
            newCondition.AcceptsReturn=true;
            newCondition.BackColor=Style.Background;
            newCondition.AccessibleName=ui.Get("conditionText");
            var input=new MotionCard {Dock=DockStyle.Fill,BackColor=Style.Background,MinimumSize=new Size(0,57),
                Margin=new Padding(0,5,6,4),Padding=new Padding(8,6,8,6)};
            input.Controls.Add(newCondition);
            last.Controls.Add(input,1,0);
            var add=Small("+",ui.Get("conditionAdd"),AddInline);
            add.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
            add.Enabled=false;
            last.Controls.Add(add,2,0);
            newCondition.TextChanged+=(s,e)=>add.Enabled=!newCondition.Composing&&!String.IsNullOrWhiteSpace(newCondition.Text);
            newCondition.CompositionEnded+=(s,e)=>add.Enabled=!String.IsNullOrWhiteSpace(newCondition.Text);
            newCondition.KeyDown+=(s,e)=>{
                if(e.KeyCode==Keys.Enter&&!e.Shift&&!newCondition.Composing) {
                    e.SuppressKeyPress=true;AddInline();
                }
            };
            list.Controls.Add(last);
            FitRows();
        } finally {list.ResumeLayout(true);}
        status.Text="";
        if(focusNew) {newCondition.Focus();listView.Reveal(newCondition);}
    }
    TableLayoutPanel CreateRow(int number) {
        var row=new TableLayoutPanel {AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=3,RowCount=1,
            Margin=new Padding(0,0,0,4),BackColor=Style.Panel};
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,40));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,37));
        var marker=Style.Label(number+".",10,Style.Muted);marker.Margin=new Padding(5,9,0,2);
        row.Controls.Add(marker,0,0);
        return row;
    }
    static Button Small(string symbol,string name,Action action) {
        var b=PairUi.Action(symbol,action);
        b.AccessibleName=name;b.Width=29;b.Height=27;
        b.Margin=new Padding(2,3,2,3);b.Anchor=AnchorStyles.Right|AnchorStyles.Top;
        return b;
    }
    void FitRows() {
        int width=Math.Max(170,listView.ViewportWidth-list.Padding.Horizontal-2);
        foreach(TableLayoutPanel row in list.Controls) {
            row.MinimumSize=new Size(width,0);row.MaximumSize=new Size(width,0);
            var label=row.GetControlFromPosition(1,0) as Label;
            if(label!=null) label.MaximumSize=new Size(Math.Max(70,width-92),0);
        }
    }
    bool UpdateRules(List<PairCondition> next) {
        var updated=next.ToArray();
        if(!save(updated)) {status.Text=ui.Get("saveFailed");return false;}
        rules=updated;return true;
    }
    void AddInline() {
        if(newCondition.Composing||String.IsNullOrWhiteSpace(newCondition.Text)) return;
        var next=rules.ToList();
        next.Add(new PairCondition {Text=newCondition.Text.Trim(),TargetLanguage=ActiveScope});
        if(UpdateRules(next)) RefreshList(true);
    }
    void Remove(int index) {
        var next=rules.ToList();next.RemoveAt(index);
        if(UpdateRules(next)) RefreshList();
    }
    void Edit(int index) {
        using(var dialog=new ConditionEditor(ui,ActiveScope,rules[index])) {
            if(dialog.ShowDialog(this)!=DialogResult.OK) return;
            var next=rules.ToList();next[index]=dialog.Condition;
            if(!UpdateRules(next)) return;
            var language=PairLanguage.Get(dialog.Condition.TargetLanguage);
            if(language!=null) PairUi.SetLanguages(languagePicker,ui,language);
            SelectTab(language!=null);
        }
    }
    sealed class ConditionEditor : Form {
        internal PairCondition Condition {get;private set;}
        internal ConditionEditor(InterfaceText ui,string currentScope,PairCondition existing) {
            PairUi.StyleForm(this);
            Text=ui.Get(existing==null?"conditionAdd":"conditionEdit");
            ClientSize=new Size(510,255);
            MinimumSize=new Size(440,248);
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=MaximizeBox=MinimizeBox=false;
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(14),RowCount=4,ColumnCount=1};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,27));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,existing==null?0:49));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,45));
            Controls.Add(layout);
            var currentLanguage=PairLanguage.Get(currentScope);
            string scopeName=currentLanguage==null?ui.Get("conditionGlobalTab"):currentLanguage.Name(ui);
            var scopeLabel=Style.Label(ui.Get("conditionScope")+(existing==null?" · "+scopeName:""),10,Style.Muted);
            scopeLabel.Dock=DockStyle.Fill;
            layout.Controls.Add(scopeLabel,0,0);
            var languages=PairLanguage.Available;
            MotionPicker scope=null;
            if(existing!=null) {
                scope=new MotionPicker {AccessibleName=scopeLabel.Text};
                int initial=Array.IndexOf(languages,currentLanguage)+1;
                scope.SetChoices(new[]{ui.Get("conditionAll")}.Concat(languages.Select(language=>language.Name(ui))).ToArray(),initial);
                layout.Controls.Add(scope,0,1);
            }
            var input=(InputBox)Style.Box(false,13);
            input.MaxLength=Math.Max(PairCondition.TextLimit,existing==null?0:existing.Text.Length);
            input.AcceptsTab=false;
            input.AccessibleName=ui.Get("conditionText");
            input.Text=existing==null?"":existing.Text;
            layout.Controls.Add(PairUi.CardField(Style.Scrollable(input)),0,2);
            var actions=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
            layout.Controls.Add(actions,0,3);
            var apply=PairUi.Action(ui.Get("save"),()=>{
                string target=scope==null?currentScope:scope.SelectedIndex==0?"":languages[scope.SelectedIndex-1].Code;
                Condition=new PairCondition{Text=input.Text.Trim(),TargetLanguage=target};
                DialogResult=DialogResult.OK;
            });
            var cancel=PairUi.Action(ui.Get("cancel"),()=>DialogResult=DialogResult.Cancel);
            actions.Controls.AddRange(new Control[]{apply,cancel});
            CancelButton=cancel;AcceptButton=apply;
            Action refresh=()=>apply.Enabled=!input.Composing&&!String.IsNullOrWhiteSpace(input.Text);
            input.TextChanged+=(s,e)=>refresh();
            input.CompositionStarted+=(s,e)=>refresh();
            input.CompositionEnded+=(s,e)=>refresh();
            Shown+=(s,e)=>input.Focus();
            refresh();
        }
    }
}
}
