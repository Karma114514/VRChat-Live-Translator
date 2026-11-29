using System;
using System.Drawing;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly IconButton[] clearSource={new IconButton("clear"),new IconButton("clear")};
    readonly IconButton[] situationButtons={new IconButton("situation"),new IconButton("situation")};
    readonly RowStyle[] situationRows={new RowStyle(SizeType.Absolute,0),new RowStyle(SizeType.Absolute,0)};
    readonly ColumnStyle[] situationColumns={new ColumnStyle(SizeType.Absolute,0),new ColumnStyle(SizeType.Absolute,0)};
    readonly ColumnStyle[] clearColumns={new ColumnStyle(SizeType.Absolute,0),new ColumnStyle(SizeType.Absolute,0)};
    readonly InputBox[] situationFields=new InputBox[2];
    string activeSituation="";
    bool situationOpen,changingSituation;

    void AddSituationControls(TableLayoutPanel content,int side) {
        var open=situationButtons[side];
        open.Borderless=true;
        open.Click+=(s,e)=>{
            situationOpen=true;
            RefreshSituation();
            situationFields[side].Focus();
        };
        content.Controls.Add(open,6,0);
        var clear=clearSource[side];
        clear.Borderless=true;
        clear.Click+=(s,e)=>Clear();
        content.Controls.Add(clear,7,0);
        var box=new MotionCard {Dock=DockStyle.Fill,BackColor=Style.Background,Margin=new Padding(5,4,6,2),Padding=new Padding(11,3,3,3)};
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,34));
        var field=situationFields[side]=new InputBox {Dock=DockStyle.Fill,Multiline=false,Margin=new Padding(0,7,2,0),
            MaxLength=PairCondition.TextLimit,BorderStyle=BorderStyle.None,BackColor=Style.Background,ForeColor=Style.Text};
        field.TextChanged+=(s,e)=>{if(!field.Composing&&!changingSituation) SetSituation(field.Text,true);};
        field.CompositionEnded+=(s,e)=>{if(!changingSituation) SetSituation(field.Text,true);};
        layout.Controls.Add(field,0,0);
        var close=new IconButton("clear"){Borderless=true,Margin=Padding.Empty};
        close.Click+=(s,e)=>SetSituation("",false);
        close.AccessibleName=ui.Get("situationClose");
        layout.Controls.Add(close,1,0);
        box.Controls.Add(layout);
        content.Controls.Add(box,0,2);content.SetColumnSpan(box,content.ColumnCount);
    }
    void SetSituation(string value,bool visible) {
        activeSituation=value??"";
        if(activeSituation.Length>PairCondition.TextLimit) activeSituation=activeSituation.Substring(0,PairCondition.TextLimit);
        situationOpen=visible;
        changingSituation=true;
        try {
            foreach(var field in situationFields)
                if(field!=null&&!field.Composing&&field.Text!=activeSituation) field.Text=activeSituation;
        } finally {changingSituation=false;}
        RefreshSituation();
    }
    void RefreshSituation() {
        int original=1-ResultSide;
        bool canClear=editors[0].TextLength>0||editors[1].TextLength>0||voice!=null||pendingVoiceText!=null||screenshotOperation!=null;
        for(int i=0;i<2;i++) {
            situationColumns[i].Width=i==original?42:0;
            clearColumns[i].Width=i==original?34:0;
            situationRows[i].Height=i==original&&situationOpen?45:0;
            situationButtons[i].Visible=i==original;
            clearSource[i].Visible=i==original;clearSource[i].Enabled=canClear;
            Tooltip(situationButtons[i],ui.Get("situationTitle"));
            Tooltip(clearSource[i],ui.Get("clearBoth"));
            if(situationFields[i]!=null) {
                string name=ui.Get("situationTitle");
                if(situationFields[i].AccessibleName!=name) situationFields[i].AccessibleName=name;
                SetTooltipText(situationFields[i],ui.Get("situationHint"));
            }
        }
    }
    Settings ReplySettings(bool includeSituation=true) {
        var draft=settings.Clone();
        if(includeSituation&&situationOpen) draft.PairSituation=activeSituation.Trim();
        return draft;
    }
    void ToggleSituationRecording() {
        if(settingsOpen||resourcesDisposed||IsComposing()) return;
        if(voice!=null) {
            if(voice.Situation&&voice.CanStop) FinishRecording(voice);
            return;
        }
        if(!VoiceReady()) return;
        StartRecording(null,true);
    }
    void CloseVrSituation() {
        if(voice!=null&&voice.Situation) {voice.Cancel.Cancel();voice.End.TrySetResult(false);}
        SetSituation("",false);
    }
}
}
