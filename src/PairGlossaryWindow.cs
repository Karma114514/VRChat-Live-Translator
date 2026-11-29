using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    bool sourceFromVoice;

    void OpenGlossary() {
        int input=source>=0?source:(settings.PairSwapped?1:0);
        var from=languages[input]==PairLanguage.Auto?PairLanguage.Get(ui.Code):languages[input];
        var to=languages[1-input]==PairLanguage.Auto?PairLanguage.Get(ui.Code):languages[1-input];
        if(from==to) to=PairLanguage.Get(from.Code=="en"?"es":"en");
        using(var dialog=new PairGlossaryWindow(ui,settings,api,from,to,SaveGlossary))
            dialog.ShowDialog(this);
    }
    bool SaveGlossary(bool enabled,GlossaryCategory[] categories) {
        var next=settings.Clone();
        next.GlossaryEnabled=enabled;
        next.Glossaries=categories;
        try {next.Save();} catch {return false;}
        settings=next;
        if(listenSession!=null) listenSession.UpdateGlossaries(next.ActiveGlossaries);
        return true;
    }
}

internal sealed class PairGlossaryWindow : Form {
    readonly InterfaceText ui;
    readonly Settings settings;
    readonly Api api;
    readonly PairLanguage from,to;
    readonly Func<bool,GlossaryCategory[],bool> save;
    readonly ThemeSwitch allSwitch=new ThemeSwitch {Dock=DockStyle.Fill};
    readonly ThemeSwitch categorySwitch=new ThemeSwitch {Dock=DockStyle.Fill};
    readonly MotionPicker categoryPicker=new MotionPicker {CornerRadius=8};
    readonly MotionPicker viewLanguage=new MotionPicker {CornerRadius=8};
    readonly Label status=Style.Label("",10,Style.Muted),pageNumber=Style.Label("",10,Style.Muted);
    readonly Button create,removeCategory,add,edit,remove,search,previous,next;
    readonly DataGridView grid;
    GlossaryCategory[] categories;
    bool enabled,refreshing;
    int category=-1,page;
    GlossaryCategory Current {get {return category>=0&&category<categories.Length?categories[category]:null;}}
    GlossaryTerm[] Terms {get {return Current==null?new GlossaryTerm[0]:Current.Terms??new GlossaryTerm[0];}}
    GlossaryTerm Selected {get {return grid.CurrentRow==null?null:grid.CurrentRow.Tag as GlossaryTerm;}}
    int PageSize {get {return Math.Max(1,(grid.ClientSize.Height-grid.ColumnHeadersHeight-3)/grid.RowTemplate.Height);}}

    internal PairGlossaryWindow(InterfaceText ui,Settings settings,Api api,PairLanguage from,PairLanguage to,
        Func<bool,GlossaryCategory[],bool> save) {
        this.ui=ui;this.settings=settings;this.api=api;this.from=from;this.to=to;this.save=save;
        enabled=settings.GlossaryEnabled;
        categories=(settings.Glossaries??new GlossaryCategory[0]).Where(item=>item!=null).ToArray();
        category=Array.FindIndex(categories,item=>item.Enabled);
        if(category<0&&categories.Length>0) category=0;
        StartPosition=FormStartPosition.CenterParent;
        PairUi.StyleForm(this);
        Text=ui.Get("glossaryTitle");
        ShowInTaskbar=MinimizeBox=false;
        ClientSize=new Size(806,485);
        MinimumSize=new Size(700,400);
        var layout=GlossaryUi.Layout(45,47,-1,43,38);
        Controls.Add(layout);
        var header=GlossaryUi.Columns(-1,216);
        var title=Style.Label(Text,21,Style.Text);title.Anchor=AnchorStyles.Left;
        header.Controls.Add(title,0,0);header.Controls.Add(allSwitch,1,0);
        allSwitch.Text=ui.Get("glossaryEnabled");
        layout.Controls.Add(header,0,0);
        var toolbar=GlossaryUi.Columns(-1,142,142,100);
        categoryPicker.AccessibleName=ui.Get("glossaryCategory");
        toolbar.Controls.Add(categoryPicker,0,0);
        categorySwitch.Text=ui.Get("glossaryUseCategory");
        toolbar.Controls.Add(categorySwitch,1,0);
        create=GlossaryUi.Action(ui.Get("glossaryNewCategory"),CreateCategory);
        removeCategory=GlossaryUi.Action(ui.Get("glossaryDeleteCategory"),DeleteCategory);
        toolbar.Controls.Add(create,2,0);toolbar.Controls.Add(removeCategory,3,0);
        layout.Controls.Add(toolbar,0,1);
        grid=GlossaryUi.Table(ui);
        layout.Controls.Add(PairUi.CardField(grid),0,2);
        var navigation=GlossaryUi.Columns(205,-1,40,62,40);
        viewLanguage.AccessibleName=ui.Get("glossaryDirection");
        viewLanguage.SetChoices(new[]{ui.Get("glossaryCurrentLanguages"),ui.Get("glossaryAllLanguages")},0);
        navigation.Controls.Add(viewLanguage,0,0);
        status.Dock=DockStyle.Fill;status.AutoSize=false;
        navigation.Controls.Add(status,1,0);
        previous=GlossaryUi.Action("‹",()=>MovePage(-1));
        next=GlossaryUi.Action("›",()=>MovePage(1));
        previous.AccessibleName=ui.Get("back");next.AccessibleName=ui.Get("setupNext");
        pageNumber.TextAlign=ContentAlignment.MiddleCenter;pageNumber.Dock=DockStyle.Fill;
        navigation.Controls.Add(previous,2,0);navigation.Controls.Add(pageNumber,3,0);navigation.Controls.Add(next,4,0);
        layout.Controls.Add(navigation,0,4);
        var actions=GlossaryUi.Columns(152,118,118,118,-1);
        search=GlossaryUi.Action(ui.Get("glossarySearch"),Search);
        add=GlossaryUi.Action(ui.Get("glossaryAddTerm"),()=>EditTerm(null));
        edit=GlossaryUi.Action(ui.Get("glossaryEditTerm"),()=>EditTerm(Selected));
        remove=GlossaryUi.Action(ui.Get("glossaryRemove"),RemoveTerm);
        actions.Controls.Add(search,0,0);actions.Controls.Add(add,1,0);actions.Controls.Add(edit,2,0);actions.Controls.Add(remove,3,0);
        layout.Controls.Add(actions,0,3);
        allSwitch.CheckedChanged+=(s,e)=>{if(!refreshing&&!Commit(allSwitch.Checked,categories)) RefreshCategory();};
        categorySwitch.CheckedChanged+=(s,e)=>{
            if(refreshing||Current==null) return;
            if(!ReplaceCategory(new GlossaryCategory {Name=Current.Name,Enabled=categorySwitch.Checked,Terms=Terms})) RefreshCategory();
        };
        categoryPicker.SelectionChangeCommitted+=(s,e)=>{
            category=categoryPicker.SelectedIndex;page=0;status.Text="";RefreshCategory();
        };
        viewLanguage.SelectionChangeCommitted+=(s,e)=>{page=0;RenderTerms();};
        grid.SelectionChanged+=(s,e)=>RefreshButtons();
        grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0&&Selected!=null) EditTerm(Selected);};
        grid.SizeChanged+=(s,e)=>RenderTerms(Selected);
        grid.MouseWheel+=(s,e)=>MovePage(e.Delta>0?-1:1);
        Shown+=(s,e)=>RefreshCategory();
        RefreshCategory();
    }
    void RefreshButtons() {
        if(refreshing) return;
        create.Enabled=categories.Length<GlossaryCategory.Limit;
        categoryPicker.Enabled=categories.Length>0;
        categorySwitch.Enabled=removeCategory.Enabled=Current!=null;
        add.Enabled=search.Enabled=Current!=null&&Terms.Length<GlossaryCategory.TermLimit;
        edit.Enabled=remove.Enabled=Selected!=null;
    }
    void RefreshCategory() {
        refreshing=true;
        try {
            allSwitch.Checked=enabled;
            categorySwitch.Checked=Current!=null&&Current.Enabled;
            categoryPicker.SetChoices(categories.Length==0?new[]{ui.Get("glossaryNoCategories")}:categories.Select(item=>item.Name).ToArray(),
                categories.Length==0?0:category);
        } finally {refreshing=false;}
        RenderTerms();
    }
    void RenderTerms(GlossaryTerm focus=null) {
        var terms=Terms.Where(term=>term!=null&&term.Valid).ToArray();
        if(viewLanguage.SelectedIndex==0) {
            var languagePair=terms.Where(term=>term.From==from.Code&&term.To==to.Code||
                term.From==to.Code&&term.To==from.Code).ToArray();
            if(languagePair.Length!=0&&(focus==null||languagePair.Contains(focus))) terms=languagePair;
            else if(focus!=null||terms.Length!=0) viewLanguage.SelectedIndex=1;
        }
        int size=PageSize,count=Math.Max(1,(terms.Length+size-1)/size);
        int position=Array.IndexOf(terms,focus);
        page=position>=0?position/size:Math.Min(page,count-1);
        refreshing=true;
        try {
            grid.Rows.Clear();
            foreach(var term in terms.Skip(page*size).Take(size)) {
                var row=grid.Rows[GlossaryUi.AddRow(grid,term,ui)];
                if(term==focus) grid.CurrentCell=row.Cells[0];
            }
            pageNumber.Text=(page+1)+" / "+count;
            previous.Visible=next.Visible=pageNumber.Visible=count>1;
            previous.Enabled=page>0;next.Enabled=page+1<count;
        } finally {refreshing=false;}
        RefreshButtons();
    }
    void MovePage(int change) {
        if(change<0?!previous.Enabled:!next.Enabled) return;
        page+=change;
        RenderTerms();
    }
    bool Commit(bool active,GlossaryCategory[] replacement) {
        if(!save(active,replacement)) {status.Text=ui.Get("glossarySaveFailed");return false;}
        enabled=active;categories=replacement;status.Text="";
        return true;
    }
    bool ReplaceCategory(GlossaryCategory replacement) {
        var updated=(GlossaryCategory[])categories.Clone();
        updated[category]=replacement;
        return Commit(enabled,updated);
    }
    void CreateCategory() {
        using(var dialog=new GlossaryTextDialog(ui,ui.Get("glossaryNewCategory"),"glossaryCategory",48)) {
            if(dialog.ShowDialog(this)!=DialogResult.OK) return;
            if(categories.Any(item=>String.Equals(item.Name,dialog.Value,StringComparison.OrdinalIgnoreCase))) {
                status.Text=ui.Get("glossaryDuplicate");return;
            }
            if(!Commit(enabled,categories.Concat(new[]{new GlossaryCategory {Name=dialog.Value}}).ToArray())) return;
            category=categories.Length-1;page=0;RefreshCategory();
        }
    }
    void DeleteCategory() {
        if(Current==null||MessageBox.Show(this,ui.Get("glossaryDeletePrompt",Current.Name),Text,MessageBoxButtons.YesNo,
            MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        if(!Commit(enabled,categories.Where((item,index)=>index!=category).ToArray())) return;
        category=Math.Min(category,categories.Length-1);page=0;RefreshCategory();
    }
    bool SaveTerms(GlossaryTerm[] terms) {
        return ReplaceCategory(new GlossaryCategory {Name=Current.Name,Enabled=Current.Enabled,Terms=terms});
    }
    void EditTerm(GlossaryTerm term) {
        if(Current==null) return;
        using(var editor=new GlossaryTermEditor(ui,from,to,term,Terms.Where(item=>item!=term).ToArray())) {
            if(editor.ShowDialog(this)!=DialogResult.OK) return;
            var update=term==null?Terms.Concat(new[]{editor.Result}).ToArray():
                Terms.Select(item=>item==term?editor.Result:item).ToArray();
            if(SaveTerms(update)) RenderTerms(editor.Result);
        }
    }
    void RemoveTerm() {
        if(Selected==null) return;
        var term=Selected;
        if(SaveTerms(Terms.Where(item=>item!=term).ToArray())) RenderTerms();
    }
    void Search() {
        using(var dialog=new GlossarySearchWindow(ui,settings,api,from,to,Current.Name,Terms)) {
            if(dialog.ShowDialog(this)!=DialogResult.OK) return;
            if(SaveTerms(Terms.Concat(dialog.Added).ToArray())) RenderTerms(dialog.Added.FirstOrDefault());
        }
    }
}

internal static class GlossaryUi {
    internal static TableLayoutPanel Layout(params int[] rows) {
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=rows.Length,Padding=new Padding(15)};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(int row in rows)
            layout.RowStyles.Add(row<0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,row));
        return layout;
    }
    internal static TableLayoutPanel Columns(params int[] widths) {
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=widths.Length,RowCount=1,Margin=Padding.Empty};
        foreach(int width in widths)
            layout.ColumnStyles.Add(width<0?new ColumnStyle(SizeType.Percent,100):new ColumnStyle(SizeType.Absolute,width));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        return layout;
    }
    internal static Button Action(string description,Action click) {
        var button=PairUi.Action(description,click);
        button.Dock=DockStyle.Fill;
        button.Margin=new Padding(3,3,3,4);
        return button;
    }
    internal static TextBox Input(string label,int length,string text="") {
        return new TextBox {AccessibleName=label,MaxLength=length,Text=text??"",BackColor=Style.Panel,ForeColor=Style.Text,
            BorderStyle=BorderStyle.None,Dock=DockStyle.Fill};
    }
    internal static Control Field(string label,Control item,int labelWidth=156) {
        var row=Columns(labelWidth,-1);
        var caption=Style.Label(label,10,Style.Muted);caption.Dock=DockStyle.Fill;caption.AutoSize=false;
        caption.TextAlign=ContentAlignment.MiddleLeft;
        row.Controls.Add(caption,0,0);row.Controls.Add(item,1,0);
        return row;
    }
    internal static MotionPicker Languages(InterfaceText ui,PairLanguage selected) {
        var picker=new MotionPicker {CornerRadius=8,Dock=DockStyle.Fill};
        picker.SetChoices(PairLanguage.ListenSources.Select(language=>language.Name(ui)).ToArray(),
            Array.IndexOf(PairLanguage.ListenSources,selected));
        return picker;
    }
    internal static PairLanguage Language(MotionPicker picker) {
        return picker.SelectedIndex<0?null:PairLanguage.ListenSources[picker.SelectedIndex];
    }
    internal static DataGridView Table(InterfaceText ui,bool candidates=false) {
        var palette=DesktopTheme.Current;
        var table=new GlossaryGrid(candidates) {Dock=DockStyle.Fill,ReadOnly=!candidates,MultiSelect=false,RowHeadersVisible=false,
            SelectionMode=DataGridViewSelectionMode.FullRowSelect,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
            AllowUserToResizeRows=false,AllowUserToResizeColumns=false,AllowUserToOrderColumns=false,
            ScrollBars=ScrollBars.None,BorderStyle=BorderStyle.None,
            CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal,BackgroundColor=Style.Panel,GridColor=palette.Border,
            ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,ColumnHeadersHeight=33,
            ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None,
            EnableHeadersVisualStyles=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill};
        table.RowTemplate.Height=34;
        table.DefaultCellStyle=new DataGridViewCellStyle {BackColor=Style.Panel,ForeColor=Style.Text,
            SelectionBackColor=palette.Highlight,SelectionForeColor=Style.Text,Padding=new Padding(7,0,5,0)};
        table.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle {BackColor=palette.Button,ForeColor=Style.Text,
            SelectionBackColor=palette.Button,SelectionForeColor=Style.Text,Padding=new Padding(7,0,5,0)};
        string[] headings={ui.Get("glossarySource"),ui.Get("glossaryPreferred"),ui.Get("glossaryDirection"),ui.Get("glossaryEvidence")};
        for(int i=0;i<headings.Length;i++) {
            table.Columns.Add("column"+i,headings[i]);
            table.Columns[i].SortMode=DataGridViewColumnSortMode.NotSortable;
            table.Columns[i].FillWeight=new[]{31f,34f,20f,15f}[i];
            table.Columns[i].ReadOnly=true;
        }
        if(candidates) table.Columns.Add(new DataGridViewCheckBoxColumn {Name="include",HeaderText=ui.Get("glossarySelect"),
            AutoSizeMode=DataGridViewAutoSizeColumnMode.None,Width=72,ThreeState=false});
        return table;
    }
    internal static Control ScrollCandidates(DataGridView table,InterfaceText ui) {
        var grid=(GlossaryGrid)table;
        var panel=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty,BackColor=Style.Panel};
        var rail=new ThemeScrollRail(ui.Get("verticalScrollbar"),()=>Math.Max(0,grid.FirstDisplayedScrollingRowIndex),
            ()=>grid.Range,()=>grid.PageSize,grid.ScrollTo,grid.Wheel);
        panel.Controls.Add(table);panel.Controls.Add(rail);
        grid.Scroll+=(s,e)=>rail.Invalidate();
        grid.RowsAdded+=(s,e)=>rail.Invalidate();
        grid.RowsRemoved+=(s,e)=>rail.Invalidate();
        grid.SizeChanged+=(s,e)=>rail.Invalidate();
        return panel;
    }
    sealed class GlossaryGrid : DataGridView {
        readonly bool scroll;
        internal GlossaryGrid(bool scroll) {this.scroll=scroll;}
        internal int PageSize {get{return Math.Max(1,DisplayedRowCount(false));}}
        internal int Range {get{return Math.Max(0,RowCount-PageSize);}}
        internal void ScrollTo(int row) {
            int target=Math.Max(0,Math.Min(Range,row));
            if(RowCount>0&&target!=FirstDisplayedScrollingRowIndex) FirstDisplayedScrollingRowIndex=target;
        }
        internal void Wheel(int delta) {
            int lines=SystemInformation.MouseWheelScrollLines;
            ScrollTo(Math.Max(0,FirstDisplayedScrollingRowIndex)-delta*(lines<0?PageSize:lines)/120);
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            if(scroll) Wheel(e.Delta);
            else base.OnMouseWheel(e);
        }
    }
    internal static int AddRow(DataGridView grid,GlossaryTerm term,InterfaceText ui,bool candidate=false) {
        var reference=GlossaryTerm.WebReference(term.Reference);
        string direction=PairLanguage.ListenSource(term.From).Name(ui)+" ↔ "+PairLanguage.ListenSource(term.To).Name(ui);
        int index=grid.Rows.Add(term.Source,term.Translation,direction,
            reference!=null?reference.Host:candidate?ui.Get("glossaryAiOnly"):"");
        var row=grid.Rows[index];
        row.Tag=term;
        if(candidate) row.Cells["include"].Value=false;
        var link=row.Cells[3];
        if(reference!=null) link.ToolTipText=reference.AbsoluteUri;
        return index;
    }
}

internal sealed class GlossaryTextDialog : Form {
    readonly TextBox field;
    internal string Value {get {return field.Text.Trim();}}
    internal GlossaryTextDialog(InterfaceText ui,string title,string label,int limit) : this(ui,title,label,limit,"",false) {}
    internal GlossaryTextDialog(InterfaceText ui,string title,string label,int limit,string initial,bool allowEmpty) {
        PairUi.StyleForm(this);Text=title;
        StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=MinimizeBox=MaximizeBox=false;
        ClientSize=new Size(490,122);FormBorderStyle=FormBorderStyle.FixedDialog;
        var layout=GlossaryUi.Layout(42,47);Controls.Add(layout);
        field=GlossaryUi.Input(ui.Get(label),limit,initial);
        layout.Controls.Add(GlossaryUi.Field(ui.Get(label),PairUi.CardField(field)),0,0);
        var row=GlossaryUi.Columns(-1,125,125);
        var apply=GlossaryUi.Action(ui.Get("save"),()=>DialogResult=DialogResult.OK);
        var cancel=GlossaryUi.Action(ui.Get("cancel"),()=>DialogResult=DialogResult.Cancel);
        row.Controls.Add(cancel,1,0);row.Controls.Add(apply,2,0);
        layout.Controls.Add(row,0,1);
        apply.Enabled=allowEmpty||Value.Length!=0;
        field.TextChanged+=(s,e)=>apply.Enabled=allowEmpty||Value.Length!=0;
        Shown+=(s,e)=>field.Focus();AcceptButton=apply;CancelButton=cancel;
    }
}

internal sealed class GlossaryTermEditor : Form {
    internal GlossaryTerm Result {get;private set;}
    internal GlossaryTermEditor(InterfaceText ui,PairLanguage from,PairLanguage to,GlossaryTerm previous,GlossaryTerm[] other) {
        PairUi.StyleForm(this);Text=ui.Get(previous==null?"glossaryAddTerm":"glossaryEditTerm");
        StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=MinimizeBox=MaximizeBox=false;
        ClientSize=new Size(620,390);FormBorderStyle=FormBorderStyle.FixedDialog;
        var layout=GlossaryUi.Layout(43,43,43,43,43,62,-1,43);Controls.Add(layout);
        var sourceLang=GlossaryUi.Languages(ui,previous==null?from:PairLanguage.ListenSource(previous.From));
        var targetLang=GlossaryUi.Languages(ui,previous==null?to:PairLanguage.ListenSource(previous.To));
        var source=GlossaryUi.Input(ui.Get("glossarySource"),GlossaryTerm.TextLimit,previous==null?"":previous.Source);
        var preferred=GlossaryUi.Input(ui.Get("glossaryPreferred"),GlossaryTerm.TextLimit,previous==null?"":previous.Translation);
        var aliases=GlossaryUi.Input(ui.Get("glossaryAliases"),GlossaryTerm.ContextLimit,previous==null?"":previous.VoiceAliases);
        var cues=GlossaryUi.Input(ui.Get("glossaryContext"),GlossaryTerm.ContextLimit,previous==null?"":previous.VoiceContext);
        var languages=GlossaryUi.Columns(-1,-1);
        sourceLang.AccessibleName=ui.Get("glossaryFrom");targetLang.AccessibleName=ui.Get("glossaryTo");
        languages.Controls.Add(GlossaryUi.Field(sourceLang.AccessibleName,sourceLang,92),0,0);
        languages.Controls.Add(GlossaryUi.Field(targetLang.AccessibleName,targetLang,92),1,0);
        layout.Controls.Add(languages,0,0);
        int index=1;
        foreach(var field in new[]{source,preferred,aliases,cues})
            layout.Controls.Add(GlossaryUi.Field(field.AccessibleName,PairUi.CardField(field)),0,index++);
        var description=Style.Label(ui.Get("glossaryAliasHelp"),10,Style.Muted);
        description.AutoSize=false;description.Dock=DockStyle.Fill;
        layout.Controls.Add(description,0,5);
        var reference=GlossaryTerm.WebReference(previous==null?null:previous.Reference);
        if(reference!=null) {
            var link=new LinkLabel {Text=reference.Host,AutoSize=true,LinkColor=DesktopTheme.Current.Accent};
            link.LinkClicked+=(s,e)=>{
                try {Process.Start(new ProcessStartInfo(reference.AbsoluteUri){UseShellExecute=true});}
                catch (System.ComponentModel.Win32Exception) {}
            };
            layout.Controls.Add(link,0,6);
        }
        var row=GlossaryUi.Columns(-1,125,125);
        var apply=GlossaryUi.Action(ui.Get("save"),()=>{
            var item=new GlossaryTerm {From=GlossaryUi.Language(sourceLang).Code,To=GlossaryUi.Language(targetLang).Code,
                Source=source.Text.Trim(),Translation=preferred.Text.Trim(),VoiceAliases=aliases.Text.Trim(),
                VoiceContext=cues.Text.Trim(),Reference=previous==null?"":previous.Reference};
            if(!item.Valid||other.Any(existing=>existing!=null&&GlossaryTerm.SameSource(existing,item))) {
                description.Text=ui.Get("glossaryDuplicate");return;
            }
            Result=item;DialogResult=DialogResult.OK;
        });
        var cancel=GlossaryUi.Action(ui.Get("cancel"),()=>DialogResult=DialogResult.Cancel);
        row.Controls.Add(cancel,1,0);row.Controls.Add(apply,2,0);layout.Controls.Add(row,0,7);
        Action refresh=()=>apply.Enabled=GlossaryUi.Language(sourceLang)!=GlossaryUi.Language(targetLang)&&
            source.Text.Trim().Length!=0&&preferred.Text.Trim().Length!=0&&
            (aliases.Text.Trim().Length==0||GlossaryPlan.ListParts(cues.Text).Length!=0);
        foreach(var control in new[]{source,preferred,aliases,cues}) control.TextChanged+=(s,e)=>refresh();
        sourceLang.SelectedIndexChanged+=(s,e)=>refresh();targetLang.SelectedIndexChanged+=(s,e)=>refresh();
        Shown+=(s,e)=>source.Focus();AcceptButton=apply;CancelButton=cancel;
        refresh();
    }
}

internal sealed class GlossarySearchWindow : Form {
    readonly InterfaceText ui;
    readonly Settings settings;
    readonly Api api;
    readonly GlossaryTerm[] existing;
    readonly MotionPicker from,to;
    readonly TextBox description;
    readonly DataGridView candidates;
    readonly Label status=Style.Label("",10,Style.Muted);
    readonly Button run,accept;
    CancellationTokenSource pending;
    internal GlossaryTerm[] Added {get;private set;}

    internal GlossarySearchWindow(InterfaceText ui,Settings settings,Api api,PairLanguage source,PairLanguage target,
        string category,GlossaryTerm[] existing) {
        this.ui=ui;this.settings=settings;this.api=api;this.existing=existing;
        PairUi.StyleForm(this);Text=ui.Get("glossarySearch");
        StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=MinimizeBox=false;
        ClientSize=new Size(770,633);MinimumSize=new Size(680,450);
        var layout=GlossaryUi.Layout(44,43,-1,45,43);Controls.Add(layout);
        from=GlossaryUi.Languages(ui,source);to=GlossaryUi.Languages(ui,target);
        from.AccessibleName=ui.Get("glossaryFrom");to.AccessibleName=ui.Get("glossaryTo");
        var languages=GlossaryUi.Columns(-1,-1);
        languages.Controls.Add(GlossaryUi.Field(from.AccessibleName,from,98),0,0);
        languages.Controls.Add(GlossaryUi.Field(to.AccessibleName,to,98),1,0);
        layout.Controls.Add(languages,0,0);
        var search=GlossaryUi.Columns(-1,140);
        description=GlossaryUi.Input(ui.Get("glossaryQuery"),160,category);
        run=GlossaryUi.Action(ui.Get("glossarySearch"),Run);
        search.Controls.Add(PairUi.CardField(description),0,0);search.Controls.Add(run,1,0);layout.Controls.Add(search,0,1);
        candidates=GlossaryUi.Table(ui,true);
        layout.Controls.Add(PairUi.CardField(GlossaryUi.ScrollCandidates(candidates,ui)),0,2);
        status.Dock=DockStyle.Fill;status.AutoSize=false;status.Text=ui.Get("glossaryQuery");
        layout.Controls.Add(status,0,3);
        var footer=GlossaryUi.Columns(-1,135,155);
        var close=GlossaryUi.Action(ui.Get("cancel"),()=>DialogResult=DialogResult.Cancel);
        accept=GlossaryUi.Action(ui.Get("glossaryAddSelected"),AddSelected);
        footer.Controls.Add(close,1,0);footer.Controls.Add(accept,2,0);layout.Controls.Add(footer,0,4);
        Action refresh=()=>RefreshActions();
        description.TextChanged+=(s,e)=>refresh();from.SelectedIndexChanged+=(s,e)=>refresh();to.SelectedIndexChanged+=(s,e)=>refresh();
        candidates.CurrentCellDirtyStateChanged+=(s,e)=>{
            if(candidates.IsCurrentCellDirty) candidates.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        candidates.CellValueChanged+=(s,e)=>refresh();
        candidates.CellDoubleClick+=(s,e)=>{if(e.ColumnIndex<4) EditCandidate(e.RowIndex);};
        CancelButton=close;
        AcceptButton=run;
        Shown+=(s,e)=>{description.Focus();description.SelectAll();};
        FormClosing+=(s,e)=>{if(pending!=null) pending.Cancel();};
        RefreshActions();
    }
    void RefreshActions() {
        bool ready=pending==null;
        run.Enabled=ready&&GlossaryUi.Language(from)!=GlossaryUi.Language(to)&&description.Text.Trim().Length>0;
        accept.Enabled=ready&&CheckedRows().Any();
        from.Enabled=to.Enabled=description.Enabled=ready;
    }
    IEnumerable<DataGridViewRow> CheckedRows() {
        return candidates.Rows.Cast<DataGridViewRow>().Where(row=>Equals(row.Cells["include"].Value,true));
    }
    async void Run() {
        if(!run.Enabled) return;
        if(!settings.Translation.IsConfigured) {status.Text=ui.Get("configureProvider");return;}
        var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(32));pending=cancel;
        candidates.Rows.Clear();status.Text=ui.Get("glossarySearching");
        RefreshActions();
        try {
            var result=await api.FindGlossaryTerms(settings,description.Text.Trim(),GlossaryUi.Language(from),GlossaryUi.Language(to),ui,cancel.Token);
            if(IsDisposed||Disposing) return;
            foreach(var term in result.Terms.Where(term=>!existing.Any(item=>item!=null&&GlossaryTerm.SameSource(item,term))))
                GlossaryUi.AddRow(candidates,term,ui,true);
            candidates.ClearSelection();
            status.Text=ui.Get(candidates.Rows.Count==0?"glossaryNoResults":result.UsedSearch?"glossaryReview":"glossaryReviewOffline");
        } catch(OperationCanceledException) {if(!IsDisposed&&!Disposing) status.Text=ui.Get("translateTimeout");}
        catch(ApiResponseException ex) {if(!IsDisposed&&!Disposing) status.Text=ex.Message;}
        catch(HttpRequestException) {if(!IsDisposed&&!Disposing) status.Text=ui.Get("translateNetworkFailed");}
        catch(Exception) {if(!IsDisposed&&!Disposing) status.Text=ui.Get("glossaryNoResults");}
        finally {
            pending=null;cancel.Dispose();
            if(!IsDisposed&&!Disposing) RefreshActions();
        }
    }
    void EditCandidate(int index) {
        if(index<0||pending!=null) return;
        var row=candidates.Rows[index];
        var candidate=(GlossaryTerm)row.Tag;
        var other=existing.Concat(candidates.Rows.Cast<DataGridViewRow>().Where(item=>item!=row).Select(item=>(GlossaryTerm)item.Tag)).ToArray();
        using(var dialog=new GlossaryTermEditor(ui,GlossaryUi.Language(from),GlossaryUi.Language(to),candidate,other)) {
            if(dialog.ShowDialog(this)!=DialogResult.OK) return;
            candidates.Rows.RemoveAt(index);
            var edited=candidates.Rows[GlossaryUi.AddRow(candidates,dialog.Result,ui,true)];
            edited.Selected=true;
            edited.Cells["include"].Value=true;
        }
    }
    void AddSelected() {
        var added=CheckedRows().Select(row=>(GlossaryTerm)row.Tag).ToArray();
        if(added.Length+existing.Length>GlossaryCategory.TermLimit) {status.Text=ui.Get("glossaryLimit");return;}
        Added=added;DialogResult=DialogResult.OK;
    }
}
}
