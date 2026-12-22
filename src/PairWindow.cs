using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

namespace VrLanguage {
internal sealed partial class PairWindow : Form {
    [DllImport("user32.dll")]
    static extern bool RedrawWindow(IntPtr window,IntPtr updateRectangle,IntPtr updateRegion,uint flags);
    const uint RedrawWorkspace=0x0001|0x0004|0x0080|0x0100; // Invalidate, erase, include children, update now.
    readonly Api api;
    readonly VrHistory vrHistory=new VrHistory(System.IO.Path.Combine(Settings.Folder,"screenshot-favorites"));
    readonly EventWaitHandle show;
    readonly Action<string> writeClipboard;
    readonly Timer debounce=new Timer { Interval=650 };
    readonly Timer activation=new Timer { Interval=200 };
    readonly ToolTip tips=new ToolTip();
    readonly MotionPicker[] selectors={new MotionPicker(),new MotionPicker()};
    readonly InputBox[] editors={(InputBox)Style.Box(false,17),(InputBox)Style.Box(false,17)};
    readonly Label[] headings={Style.Label("",12,Style.Text),Style.Label("",12,Style.Text)};
    readonly Button[] copies={new IconButton("copy"),new IconButton("copy")};
    readonly MotionCard[] panes=new MotionCard[2];
    readonly Control[] paneTitleRows=new Control[2];
    readonly TableLayoutPanel[] paneContents=new PaintLayout[2];
    readonly EditorSplit split=new EditorSplit { Dock=DockStyle.Fill,Margin=Padding.Empty };
    readonly MotionTween editorFocusMotion=new MotionTween();
    readonly ColumnStyle[] recordColumns={new ColumnStyle(SizeType.Absolute,0),new ColumnStyle(SizeType.Absolute,0)};
    int focusedEditor=-1;
    bool editorFocusAnimating;
    float editorShare=47;
    readonly Button swap=new IconButton("swap");
    readonly IconButton toolsButton=new IconButton("drawer");
    readonly IconButton settingsButton=new IconButton("settings");
    readonly IconButton translationOptionsButton=new IconButton("optionsUp");
    readonly Panel rail=new Panel { Dock=DockStyle.Fill,Margin=Padding.Empty };
    readonly ColumnStyle railWidth=new ColumnStyle(SizeType.Absolute,112);
    readonly Panel languageHeader=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
    readonly RowStyle languageHeaderHeight=new RowStyle(SizeType.Absolute,52);
    readonly Panel footer=new Panel {Dock=DockStyle.Fill,Margin=Padding.Empty};
    readonly RowStyle footerHeight=new RowStyle(SizeType.Absolute,58);
    readonly Panel footerFeedback=new Panel {Margin=Padding.Empty};
    bool footerWrapped,footerTextOnly;
    readonly MotionButton translate;
    readonly Label status=Style.Label("",10,Style.Muted);
    readonly Button configure;
    readonly Panel configureHost=new Panel { Dock=DockStyle.Left,Width=119,Padding=new Padding(4,8,5,8) };
    readonly Size workspaceMinimum;

    Settings settings;
    InterfaceText ui;
    readonly PairLanguage[] languages;
    CancellationTokenSource request;
    int revision;
    int source=-1, translatedSide=-1;
    bool currentResult,updating,stacked,layoutReady,resourcesDisposed,compactRail;
    VrPanel vrPanel;
    VrOptions vrOptions;

    public PairWindow(Settings initial,Api api,EventWaitHandle show,Action<string> writeClipboard=null,
        Func<byte[],CancellationToken,Task> playWave=null) {
        settings=initial;
        this.api=api;
        this.show=show;
        this.writeClipboard=writeClipboard??Clipboard.SetText;
        this.playWave=playWave??WavePlayback.PlayAsync;
        ui=new InterfaceText(initial.InterfaceLanguage);
        languages=PairLanguage.Defaults(settings,ui);
        if(settings.PairSwapped) Array.Reverse(languages);
        SpeechMode.Normalize(settings,languages[0],languages[1]);
        SetStyle(ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
        PairUi.StyleForm(this);
        ClientSize=new Size(1150,638);
        MinimumSize=new Size(423,465);
        workspaceMinimum=MinimumSize;
        StartPosition=FormStartPosition.CenterScreen;
        var root=new PaintLayout { Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty };
        root.ColumnStyles.Add(railWidth);
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        Controls.Add(root);
        root.Controls.Add(rail,0,0);
        rail.BackColor=DesktopTheme.Current.Rail;
        rail.Paint+=(s,e)=>{
            using(var pen=new Pen(DesktopTheme.Current.Border))
                e.Graphics.DrawLine(pen,rail.Width-1,0,rail.Width-1,rail.Height);
        };
        toolsButton.Dock=settingsButton.Dock=DockStyle.None;
        rail.Controls.Add(toolsButton);
        rail.Controls.Add(settingsButton);
        rail.SizeChanged+=(s,e)=>PlaceRailButtons();
        PlaceRailButtons();
        toolsButton.Click+=(s,e)=>ToggleToolsDrawer();
        listenButton.Click+=(s,e)=>OpenListening();
        var layout=new TranslationLayout {Dock=DockStyle.Fill,Padding=new Padding(17,12,17,8),ColumnCount=1,RowCount=5,Margin=Padding.Empty};
        layout.RowStyles.Add(languageHeaderHeight);
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,60));
        layout.RowStyles.Add(listenRow);
        layout.RowStyles.Add(voiceChoiceRow);
        layout.RowStyles.Add(footerHeight);
        root.Controls.Add(layout,1,0);
        foreach(var control in new Control[]{selectors[0],swap,selectors[1],historyButton}) {
            control.Dock=DockStyle.None;
            languageHeader.Controls.Add(control);
        }
        layout.Controls.Add(languageHeader,0,0);
        languageHeader.SizeChanged+=(s,e)=>ArrangeLanguageHeader();
        historyButton.Click+=(s,e)=>ToggleDesktopHistory();
        SizeChanged+=(s,e)=>PositionSidePanels();
        Deactivate+=(s,e)=>{CloseModes(true);CloseTranslationDrawer();};
        SizeChanged+=(s,e)=>CloseModes(true);
        LocationChanged+=(s,e)=>{CloseToolsDrawer();CloseTranslationDrawer();PositionSidePanels();};
        layout.Controls.Add(split,0,1);

        for(int i=0;i<2;i++) {
            int side=i;
            panes[i]=MakePane(i);
            editors[i].TextChanged+=(s,e)=>Edited(side);
            editors[i].CompositionStarted+=(s,e)=> {
                InvalidatePending();
                UpdateActions();
            };
            editors[i].CompositionEnded+=(s,e)=>Queue();
            selectors[i].SelectionChangeCommitted+=(s,e)=>CommitMainLanguage(side);
            copies[i].Click+=(s,e)=>Copy(side);
            chatboxButtons[i].Ticket=()=>ChatboxTicket(side);
            chatboxButtons[i].Submit=ticket=>SendChatbox(side,ticket,true);
            voiceSendButtons[i].Ticket=()=>VoiceSendTicket(side);
            voiceSendButtons[i].Submit=ticket=>SubmitVoiceSend(side,ticket);
            reviseButtons[i].Ticket=undoButtons[i].Ticket=chatboxButtons[i].Ticket;
            reviseButtons[i].Submit=ticket=>OpenReplyChange(side,ticket);
            undoButtons[i].Submit=ticket=>UndoReply(side,ticket);
        }
        swap.Click+=(s,e)=>Swap();
        settingsButton.Click+=(s,e)=>OpenSettings();
        translate=(MotionButton)PairUi.Action("",TranslateNow);
        translate.CornerRadius=8;
        translate.BackColor=DesktopTheme.Current.Primary;
        translate.ForeColor=DesktopTheme.Current.OnPrimary;
        translationOptionsButton.Font=new Font("Microsoft YaHei UI",10);
        translationOptionsButton.Click+=(s,e)=>ToggleTranslationDrawer();
        configure=PairUi.Action("",OpenProviderSettings);
        layout.Controls.Add(listenHost,0,2);
        layout.Controls.Add(VoiceChoicePanel(),0,3);
        layout.Controls.Add(footer,0,4);
        configure.Dock=DockStyle.Fill;
        configureHost.Controls.Add(configure);
        status.AutoSize=false;
        status.Dock=DockStyle.Fill;
        status.TextAlign=ContentAlignment.MiddleLeft;
        status.Padding=new Padding(4,0,5,0);
        status.AccessibleRole=AccessibleRole.StatusBar;
        footerFeedback.Controls.Add(status);
        footerFeedback.Controls.Add(configureHost);
        foreach(var action in new[]{captureButton,listenButton,translationOptionsButton,translate}) {
            action.Dock=DockStyle.None;
            footer.Controls.Add(action);
        }
        footer.Controls.Add(footerFeedback);
        footer.SizeChanged+=(s,e)=>ArrangeFooter();
        configureHost.VisibleChanged+=(s,e)=>ArrangeFooter();
        status.TextChanged+=(s,e)=>ArrangeFooter();

        debounce.Tick+=(s,e)=>{ debounce.Stop(); if(source>=0) BeginTranslation(automatic:true); };
        activation.Tick+=(s,e)=>{
            if(this.show!=null&&this.show.WaitOne(0)) {
                if(screenshotOverlay!=null) CancelScreenshotFromWindow();
                if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
                Activate();
            }
        };
        if(show!=null) activation.Start();
        split.SizeChanged+=(s,e)=>Arrange();
        SizeChanged+=(s,e)=>{FitListeningArea();ArrangeRail();QueueWorkspaceRefresh();};
        DpiChanged+=(s,e)=>QueueWorkspaceRefresh();
        Arrange();
        var savedAppearance=DesktopTheme.FromId(initial.DesktopAppearance);
        if(savedAppearance!=DesktopTheme.Current) {
            var previous=DesktopTheme.Current;
            DesktopTheme.Current=savedAppearance;
            DesktopTheme.Refresh(this,previous,savedAppearance);
        }
        ArrangeRail();
        Arrange();
        RefreshLabels();
        ShowIdle();
        InitializeVoice();
        InitializeScreenshot();
        UpdateActions();
        Shown+=(s,e)=>{if(settings.VrOverlayEnabled) GetVrPanel().StartAfterLaunch();};
    }
    void ArrangeRail() {
        CloseToolsDrawer();
        CloseTranslationDrawer();
        bool compact=ClientSize.Width<755;
        SizeRail(compact);
        if(compactRail==compact) {Arrange();return;}
        compactRail=compact;
        RefreshRailCaptions();
        Arrange();
        UpdateActions();
    }
    void SizeRail(bool compact) {
        int width=compact?56:Math.Max(settingsButton.CaptionWidth(ui.Get("settings"),"",true),
            toolsButton.CaptionWidth(ui.Get("toolsDrawer"),"",true))+18;
        if(railWidth.Width!=width) railWidth.Width=width;
    }
    void RefreshRailCaptions() {
        settingsButton.SetCaption(compactRail?"":ui.Get("settings"),"");
        toolsButton.SetCaption(compactRail?"":ui.Get("toolsDrawer"),"");
        Tooltip(toolsButton,ui.Get("toolsDrawer"));
        UpdateRecordCaption();
        UpdateCaptureCaption();
        RefreshListenButton();
        RefreshVoiceSend();
    }
    void PlaceRailButtons() {
        int inset=9*DeviceDpi/96,row=Math.Max(47*DeviceDpi/96,settingsButton.Font.Height+16);
        int bottom=rail.ClientSize.Height-12*DeviceDpi/96;
        int width=Math.Max(8,rail.ClientSize.Width-2*inset);
        PlaceActionButton(toolsButton,inset,bottom-2*row,width,row);
        PlaceActionButton(settingsButton,inset,bottom-row,width,row);
    }
    int retryRevision=-1;
    void RefreshTranslateCaption() {
        translate.Text=ui.Get(retryRevision==revision?"translateRetry":"translate")+(stacked||footerWrapped?"":"  ·  Ctrl+Enter");
    }

    bool arrangingFooter,arrangingLanguageHeader,workspaceRefreshQueued;
    void ArrangeLanguageHeader() {
        int available=languageHeader.ClientSize.Width;
        if(available<150||arrangingLanguageHeader) return;
        arrangingLanguageHeader=true;
        try {
            int pixels=Math.Max(1,DeviceDpi);
            int swapWidth=50*pixels/96,historyWidth=48*pixels/96;
            int height=Math.Max(52*pixels/96,selectors[0].Font.Height+24);
            int first=selectors[0].CaptionColumnWidth,second=selectors[1].CaptionColumnWidth;
            int room=available-swapWidth-historyWidth;
            bool twoRows=first+second>room;
            if(twoRows) {
                int actionWidth=Math.Max(swapWidth,historyWidth);
                PlaceActionButton(selectors[0],0,0,available-actionWidth,height);
                PlaceActionButton(selectors[1],0,height,available-actionWidth,height);
                PlaceActionButton(swap,available-actionWidth,0,actionWidth,height);
                PlaceActionButton(historyButton,available-actionWidth,height,actionWidth,height);
            } else {
                int preferred=214*pixels/96;
                first=Math.Min(room-second,Math.Max(first,preferred));
                second=Math.Min(room-first,Math.Max(second,preferred));
                PlaceActionButton(selectors[0],0,0,first,height);
                PlaceActionButton(swap,first,0,swapWidth,height);
                PlaceActionButton(selectors[1],first+swapWidth,0,second,height);
                PlaceActionButton(historyButton,available-historyWidth,0,historyWidth,height);
            }
            int total=twoRows?2*height:height;
            if(languageHeaderHeight.Height!=total) languageHeaderHeight.Height=total;
        } finally {arrangingLanguageHeader=false;}
    }
    void ArrangeFooter() {
        if(translate==null||footer.Width<=0||arrangingFooter) return;
        arrangingFooter=true;
        footer.SuspendLayout();
        try {
            int available=footer.ClientSize.Width;
            string captureKey=DesktopShortcutText(DesktopShortcutAction.Screenshot);
            string listenKey=DesktopShortcutText(DesktopShortcutAction.Listen);
            string listen=ui.Get("listenTitle");
            int shot=captureButton.CaptionWidth(ui.Get("screenshotTranslate"),captureKey,true);
            int hear=listenButton.CaptionWidth(listen,listenKey,true);
            footerTextOnly=shot+hear>available;
            if(footerTextOnly) {
                shot=captureButton.CaptionWidth(ui.Get("screenshotButtonShort"),captureKey,false);
                hear=listenButton.CaptionWidth(listen,listenKey,false);
                if(shot+hear>available) {
                    // Keep the complete captions at minimum size. Longer shortcuts stay in the tooltips.
                    shot=captureButton.CaptionWidth(ui.Get("screenshotButtonShort"),"",false);
                    hear=listenButton.CaptionWidth(listen,"",false);
                }
            }
            bool wrapTools=shot+hear>available;
            int options=translationOptionsButton.CaptionWidth(ui.Get("translationOptionsShort"),"",true);
            int captionWidth=Math.Max(InterfaceCaption.Width(ui.Get("translate"),translate.Font),InterfaceCaption.Width(ui.Get("translateRetry"),translate.Font));
            int wideTranslate=captionWidth+InterfaceCaption.Width("  ·  Ctrl+Enter",translate.Font)+26;
            footerWrapped=stacked||available<shot+hear+options+wideTranslate+170;
            int shortTranslate=captionWidth+26;
            bool optionsTextOnly=options+shortTranslate>available;
            if(optionsTextOnly) options=translationOptionsButton.CaptionWidth(ui.Get("translationOptionsShort"),"",false);
            translationOptionsButton.TextOnly=optionsTextOnly;
            int translateWidth=footerWrapped?shortTranslate:wideTranslate;
            int rowHeight=Math.Max(54*DeviceDpi/96, record.Font.Height+26);
            PlaceActionButton(captureButton,0,0,shot,rowHeight);
            PlaceActionButton(listenButton,wrapTools?0:shot,wrapTools?rowHeight:0,hear,rowHeight);
            int x=footerWrapped?0:shot+hear;
            int y=footerWrapped?rowHeight*(wrapTools?2:1):0;
            int reservedFeedbackWidth=status.Padding.Horizontal+(configureHost.Visible?configureHost.Width:0);
            int inlineWidth=available-x-options-translateWidth;
            int inlineText=inlineWidth-reservedFeedbackWidth;
            bool ownFeedbackRow=inlineText<=0||configureHost.Visible&&inlineText<150*DeviceDpi/96||
                InterfaceCaption.WrappedHeight(status.Text,status.Font,inlineText)>rowHeight-8;
            int statusHeight=ownFeedbackRow?Math.Max(configureHost.Visible?rowHeight:0,
                InterfaceCaption.WrappedHeight(status.Text,status.Font,available-reservedFeedbackWidth)+6):0;
            int translateHeight=Math.Max(39*DeviceDpi/96,translate.Font.Height+16);
            PlaceActionButton(translationOptionsButton,available-translateWidth-options,y,options,rowHeight);
            PlaceActionButton(translate,available-translateWidth,y+(rowHeight-translateHeight)/2,translateWidth,translateHeight+4);
            footerFeedback.Bounds=ownFeedbackRow?new Rectangle(0,y+rowHeight,available,statusHeight):
                new Rectangle(x,y,inlineWidth,rowHeight);
            int footerNeeded=y+rowHeight+statusHeight;
            if(footerHeight.Height!=footerNeeded) {
                footerHeight.Height=footerNeeded;
                QueueWorkspaceRefresh();
            }
            captureButton.TextOnly=listenButton.TextOnly=footerTextOnly;
            UpdateCaptureCaption();
            RefreshListenButton();
            RefreshTranslationOptionsButton();
            RefreshTranslateCaption();
        } finally {footer.ResumeLayout();arrangingFooter=false;}
    }

    void QueueWorkspaceRefresh() {
        if(workspaceRefreshQueued||resourcesDisposed||Disposing||!IsHandleCreated) return;
        workspaceRefreshQueued=true;
        BeginInvoke((Action)(()=>{
            try {
                if(resourcesDisposed||Disposing||!IsHandleCreated||WindowState==FormWindowState.Minimized) return;
                // Run after layout/style changes and after the settings dialog has returned.
                SizeRail(compactRail);
                rail.Parent.PerformLayout();
                PlaceRailButtons();
                ArrangeLanguageHeader();
                ArrangeFooter();
                footer.Parent.PerformLayout();
                for(int i=0;i<panes.Length;i++) FitPaneHeading(i);
                FitWorkspaceMinimum();
                RedrawWindow(Handle,IntPtr.Zero,IntPtr.Zero,RedrawWorkspace);
            } finally {workspaceRefreshQueued=false;}
        }));
    }

    static void PlaceActionButton(Control button,int x,int y,int width,int height) {
        var margin=button.Margin;
        button.Bounds=new Rectangle(x+margin.Left,y+margin.Top,width-margin.Horizontal,height-margin.Vertical);
    }

    string FooterShortcut(IconButton button,DesktopShortcutAction action,string caption) {
        string shortcut=DesktopShortcutText(action);
        return button.CaptionWidth(caption,shortcut,!footerTextOnly)<=button.Width+button.Margin.Horizontal?shortcut:"";
    }

    MotionCard MakePane(int side) {
        var panel=new MotionCard {BackColor=Style.Panel,Padding=new Padding(11,6,7,11) };
        const int headingHeight=51;
        var content=new PaintLayout { Dock=DockStyle.Fill,Margin=Padding.Empty,ColumnCount=10,RowCount=3 };
        paneContents[side]=content;
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        content.ColumnStyles.Add(speechColumns[side]);
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,48));
        content.ColumnStyles.Add(chatboxColumns[side]);
        content.ColumnStyles.Add(reviseColumns[side]);
        content.ColumnStyles.Add(undoColumns[side]);
        content.ColumnStyles.Add(situationColumns[side]);
        content.ColumnStyles.Add(clearColumns[side]);
        content.ColumnStyles.Add(voiceSendColumns[side]);
        content.ColumnStyles.Add(recordColumns[side]);
        content.RowStyles.Add(new RowStyle(SizeType.Absolute,headingHeight));
        content.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        content.RowStyles.Add(situationRows[side]);
        panel.Controls.Add(content);
        headings[side].AutoSize=false;
        headings[side].Dock=DockStyle.Fill;
        headings[side].TextAlign=ContentAlignment.MiddleLeft;
        content.Controls.Add(headings[side],0,0);
        content.Controls.Add(CreateSpeechButton(side),1,0);
        content.Controls.Add(copies[side],2,0);
        content.Controls.Add(chatboxButtons[side],3,0);
        content.Controls.Add(reviseButtons[side],4,0);
        content.Controls.Add(undoButtons[side],5,0);
        content.Controls.Add(voiceSendButtons[side],8,0);
        var editor=editors[side];
        editor.AcceptsTab=false;
        editor.Margin=new Padding(6,12,0,2);
        editor.Enter+=(s,e)=>FocusEditor(side);
        editor.MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left) FocusEditor(side);};
        panel.MouseDown+=(s,e)=>{if(e.Button==MouseButtons.Left) editor.Focus();};
        var scroll=Style.Scrollable(editor);
        AddReadingLayer(scroll,side);
        content.Controls.Add(scroll,0,1);
        content.SetColumnSpan(scroll,content.ColumnCount);
        AddSituationControls(content,side);
        foreach(Control action in content.Controls) if(action!=scroll&&action!=headings[side]&&action!=clearSource[side]&&content.GetRow(action)==0) content.SetRow(action,1);
        content.Controls.Remove(headings[side]);
        content.Controls.Remove(clearSource[side]);
        var titleRow=new PaintLayout {Dock=DockStyle.Top,Height=43,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
        titleRow.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,34));
        titleRow.Controls.Add(headings[side],0,0);titleRow.Controls.Add(clearSource[side],1,0);
        panel.Controls.Add(titleRow);paneTitleRows[side]=titleRow;
        titleRow.SizeChanged+=(s,e)=>{if(!editorFocusAnimating)FitPaneHeading(side);};
        content.SetRow(scroll,0);
        content.RowStyles[0].SizeType=SizeType.Percent;content.RowStyles[0].Height=100;
        content.RowStyles[1].SizeType=SizeType.Absolute;content.RowStyles[1].Height=42;
        return panel;
    }

    void Arrange() {
        bool narrow=ClientSize.Width<850;
        if(layoutReady&&stacked==narrow) {
            ApplyEditorShare(editorFocusAnimating?editorShare:EditorShare());
            return;
        }
        editorFocusMotion.Stop();
        editorFocusAnimating=false;
        layoutReady=true;
        stacked=narrow;
        for(int i=0;i<2;i++) {
            FitPaneHeading(i);
            paneContents[i].RowStyles[1].Height=narrow?28:42;
            panes[i].Padding=narrow?new Padding(7,2,5,2):new Padding(11,6,7,11);
            editors[i].Parent.Margin=narrow?new Padding(4,4,0,2):new Padding(6,12,0,2);
        }
        if(split.Controls.Count==0) split.Controls.AddRange(panes);
        UpdateCardAppearance();
        ApplyEditorShare(EditorShare());
        RefreshChatboxActions();
        RefreshReplyActions();
        ArrangeFooter();
    }

    float EditorShare() {
        if(focusedEditor<0) return stacked?50:47;
        if(stacked) {
            // Keep both a text area and its toolbar visible when the workspace is short.
            if(split.Height<300*DeviceDpi/96) return 50;
            return focusedEditor==0?56:44;
        }
        return focusedEditor==0?58:42;
    }

    void FocusEditor(int side) {
        if(focusedEditor==side) return;
        focusedEditor=side;
        if(!layoutReady||resourcesDisposed) return;
        float target=EditorShare();
        UpdateCardAppearance();
        editorFocusAnimating=Visible&&MotionTween.Enabled&&Math.Abs(editorShare-target)>.001f;
        if(editorFocusAnimating&&!stacked) {
            for(int i=0;i<panes.Length;i++) {
                int width=Math.Min(split.PaneBounds(i,false,editorShare).Width,split.PaneBounds(i,false,target).Width);
                FitPaneHeading(i,width-panes[i].Padding.Horizontal);
            }
        }
        editorFocusMotion.Run(editorShare,target,235,value=>{
            ApplyEditorShare(value);
            if(value==target&&editorFocusAnimating) {
                editorFocusAnimating=false;
                for(int i=0;i<panes.Length;i++) FitPaneHeading(i);
            }
        },editorFocusAnimating,frameHost:split);
    }

    void ApplyEditorShare(float value) {
        editorShare=value;
        split.Apply(panes[0],panes[1],stacked,value);
    }

    void FitPaneHeading(int side,int width=0) {
        var row=paneTitleRows[side];
        if(row==null||row.Width<=0) return;
        var label=headings[side];
        int textWidth=Math.Max(1,(width>0?width:row.Width)-34-label.Margin.Horizontal);
        int textHeight=InterfaceCaption.WrappedHeight(label.Text,label.Font,textWidth)+label.Margin.Vertical;
        int height=Math.Max(stacked?31:43,textHeight+3);
        if(row.Height!=height) row.Height=height;
    }

    void FitWorkspaceMinimum() {
        if(!stacked&&!listeningExpanded&&voiceChoiceRow.Height==0) {
            if(MinimumSize!=workspaceMinimum) MinimumSize=workspaceMinimum;
            return;
        }
        var layout=footer.Parent;
        int chrome=Height-ClientSize.Height;
        int panels=0;
        for(int side=0;side<panes.Length;side++) {
            var pane=panes[side];
            int content=(int)paneContents[side].RowStyles[1].Height+paneTitleRows[side].Height+
                pane.Margin.Vertical+pane.Padding.Vertical+editors[side].Parent.Margin.Vertical+38*DeviceDpi/96;
            panels=stacked?panels+content:Math.Max(panels,content);
        }
        int fixedRows=(int)(languageHeaderHeight.Height+footerHeight.Height+listenRow.Height+voiceChoiceRow.Height);
        int minimum=Math.Max(workspaceMinimum.Height,Math.Min(Screen.FromControl(this).WorkingArea.Height,
            chrome+layout.Padding.Vertical+fixedRows+panels));
        if(MinimumSize.Height!=minimum) MinimumSize=new Size(workspaceMinimum.Width,minimum);
    }

    void Tooltip(Control button,string text) {
        if(button.AccessibleName!=text) button.AccessibleName=text;
        SetTooltipText(button,text);
    }
    void SetTooltipText(Control control,string text) {
        if(tips.GetToolTip(control)!=text) tips.SetToolTip(control,text);
    }
    void RefreshLabels() {
        Text=Program.MainTitle(ui);
        for(int i=0;i<2;i++) {
            string name=languages[i].Name(ui);
            headings[i].Text=name;
            var choices=MainLanguageChoices(i);
            selectors[i].SetChoices(Array.ConvertAll(choices,language=>language.Name(ui)),Array.IndexOf(choices,languages[i]));
            Tooltip(selectors[i],ui.Get(i==(settings.PairSwapped?1:0)?"myLanguage":"otherLanguage"));
            editors[i].AccessibleName=ui.Get("languageText",name);
            foreach(Control child in editors[i].Parent.Controls)
                if(child is TextScrollRail) child.AccessibleName=ui.Get("verticalScrollbar");
            Tooltip(copies[i],ui.Get("copyLanguage",name));
        }
        Tooltip(swap,ui.Get("swap"));
        Tooltip(historyButton,ui.Get("vrHistoryTitle"));
        Tooltip(settingsButton,ui.Get("settings")+" · Ctrl+,");
        RefreshRailCaptions();
        RefreshTranslateCaption();
        RefreshTranslationOptionsButton();
        Tooltip(translate,ui.Get("translateShortcut"));
        configure.Text=ui.Get("setupButton");
        RefreshVoiceLabels();
        ArrangeRail();
        ArrangeLanguageHeader();
        ArrangeFooter();
        QueueWorkspaceRefresh();
    }
    PairLanguage[] MainLanguageChoices(int side) {
        if(languages[1-side]==PairLanguage.Auto) return PairLanguage.Available;
        var choices=new PairLanguage[PairLanguage.Available.Length+1];
        choices[0]=PairLanguage.Auto;
        Array.Copy(PairLanguage.Available,0,choices,1,PairLanguage.Available.Length);
        return choices;
    }
    void CommitMainLanguage(int side) {
        int index=selectors[side].SelectedIndex;
        var choices=MainLanguageChoices(side);
        if(index>=0&&index<choices.Length) SelectLanguage(side,choices[index]);
    }

    void SetTexts(string first,string second) {
        if(reading!=null) {
            string changed=reading.Side==0?first:second;
            if(changed!=null&&changed!=reading.Text) StopReadAloud();
        }
        updating=true;
        try {
            if(first!=null&&first!=editors[0].Text) {editors[0].Text=first;if(first.Length>0) panes[0].Pulse();}
            if(second!=null&&second!=editors[1].Text) {editors[1].Text=second;if(second.Length>0) panes[1].Pulse();}
        } finally { updating=false; }
    }
    bool HasSource() {
        return source>=0&&!String.IsNullOrWhiteSpace(editors[source].Text);
    }
    bool CanTranslateSource() {return HasSource()&&languages[1-source]!=PairLanguage.Auto;}
    int AutoSourceSide {get {return languages[0]==PairLanguage.Auto?0:languages[1]==PairLanguage.Auto?1:-1;}}
    bool IsComposing() { return editors[0].Composing||editors[1].Composing; }
    void InvalidatePending() {
        DropVrReply(true);
        resultReveal.Stop();
        ++revision;
        InvalidateVoiceSendTicket();
        romajiCopyTicket=-1;
        undoReplyText=null;
        debounce.Stop();
        CancelVoice();
        CancelScreenshot();
        StopReadAloud();
        if(request==null) return;
        request.Cancel();
        request=null;
    }
    void Edited(int side) {
        if(updating) return;
        if(editors[side].Focused) FocusEditor(side);
        InvalidatePending();
        source=side;
        sourceFromScreenshot=false;
        screenshotSourceLanguage=null;
        sourceFromVoice=false;
        currentResult=false;
        if(translatedSide==side) translatedSide=-1;
        if(translatedSide==1-side) {
            SetTexts(side==1?"":null,side==0?"":null);
            translatedSide=-1;
        }
        if(String.IsNullOrWhiteSpace(editors[side].Text)) {
            source=String.IsNullOrWhiteSpace(editors[1-side].Text)?-1:1-side;
            Queue(false);
        } else Queue();
    }
    void Queue(bool startAutomatically=true) {
        debounce.Stop();
        if(startAutomatically&&!currentResult&&CanTranslateSource()&&settings.TranslateAutomatically&&settings.Translation.IsConfigured&&
            !Api.PairTooLong(editors[source].Text)&&!IsComposing()) debounce.Start();
        ShowIdle();
        UpdateActions();
    }
    void ShowIdle() {
        if(currentResult) status.Text=ui.Get("translationReady");
        else if(HasSource()&&!CanTranslateSource()) status.Text=ui.Get("autoDetectNeedsInput");
        else if(!settings.Translation.IsConfigured) status.Text=ui.Get("configureProvider");
        else if(HasSource()&&Api.PairTooLong(editors[source].Text))
            status.Text=ui.Get("textTooLong");
        else if(HasSource()&&!settings.TranslateAutomatically)
            status.Text=ui.Get("readyToTranslate");
        else if(HasSource()) status.Text=ui.Get("autoTranslate");
        else status.Text=ui.Get("typeOrPaste");
    }
    void UpdateActions() {
        var available=settings.Translation.IsConfigured;
        configureHost.Visible=!available&&!compactRail;
        var composing=IsComposing();
        for(int i=0;i<2;i++)
            copies[i].Enabled=editors[i].TextLength>0&&(i==source||currentResult||!HasSource())&&!composing;
        RefreshSituation();
        translate.Enabled=CanTranslateSource()&&!composing;
        RefreshTranslateCaption();
        bool primary=available&&translate.Enabled&&request==null&&!currentResult;
        translate.BackColor=primary?DesktopTheme.Current.Primary:DesktopTheme.Current.Button;
        translate.ForeColor=primary?DesktopTheme.Current.OnPrimary:translate.Enabled?DesktopTheme.Current.Text:DesktopTheme.Current.Disabled;
        translate.AccessibleDescription=available?"":ui.Get("setupTranslationUnavailable");
        SetTooltipText(translate,available?ui.Get("translateShortcut"):translate.AccessibleDescription);
        UpdateQuickCopy();
        UpdateEditorPalette();
        RefreshChatboxActions();
        RefreshReplyActions();
        RefreshVoiceActions();
        RefreshReadAloudActions();
        RefreshVoiceSend();
        RefreshCaptureButton();
        UpdatePronunciations();
    }
    void UpdateEditorPalette() {
        var theme=DesktopTheme.Current;
        int output=ResultSide;
        for(int i=0;i<2;i++) {
            var editor=editors[i];
            headings[i].Text=ui.Get(originalRevision==revision?(i==output?"editorSource":"referenceText"):(i==output?"editorTranslation":"editorSource"))+"  ·  "+EditorLanguage(i).Name(ui);
            FitPaneHeading(i);
            editor.ForeColor=theme.Text;
            selectors[i].ForeColor=theme.Text;
            selectors[i].FlatAppearance.BorderColor=theme.Border;
            selectors[i].CornerRadius=8;
            selectors[i].BackColor=i==output?theme.Result:theme.Background;
        }
        UpdateCardAppearance();
        MoveRecordIcon(1-output);
    }
    void UpdateCardAppearance() {
        var theme=DesktopTheme.Current;
        int selected=focusedEditor>=0?focusedEditor:ResultSide;
        split.BackColor=theme.Background;
        for(int i=0;i<2;i++) {
            var editor=editors[i];
            bool open=i!=selected;
            var fill=open?theme.Background:theme.Result;
            if(panes[i].OpenEdge==open&&panes[i].BackColor==fill) continue;
            panes[i].OpenEdge=open;
            panes[i].BackColor=editor.BackColor=editor.Parent.BackColor=fill;
            foreach(Control region in panes[i].Controls) region.BackColor=fill;
            foreach(Control child in editor.Parent.Controls) child.BackColor=fill;
            headings[i].BackColor=fill;
        }
    }
    void UpdateQuickCopy() {
        if(drawerAutoCopy!=null) RefreshTranslationDrawerState();
    }
    void ToggleQuickCopy() {
        settings.AutoCopy=!settings.AutoCopy;
        try { settings.Save(); }
        catch {settings.AutoCopy=!settings.AutoCopy;status.Text=ui.Get("saveFailed");}
        if(!settings.AutoCopy) romajiCopyTicket=-1;
        UpdateQuickCopy();
    }
    void ToggleRomajiCopy() {
        if(!settings.AutoCopy||(languages[0].Code!="ja"&&languages[1].Code!="ja")) return;
        settings.AutoCopyJapaneseRomaji=!settings.AutoCopyJapaneseRomaji;
        try {settings.Save();}
        catch {settings.AutoCopyJapaneseRomaji=!settings.AutoCopyJapaneseRomaji;status.Text=ui.Get("saveFailed");}
        if(!settings.AutoCopyJapaneseRomaji) romajiCopyTicket=-1;
    }
    void SelectLanguage(int side,PairLanguage language) {
        if(language==null||language==languages[side]) return;
        if(language==PairLanguage.Auto&&languages[1-side]==PairLanguage.Auto) {RefreshLabels();return;}
        if(language==languages[1-side]) { Swap(); return; }
        CancelVoiceSend(false);
        InvalidatePending();
        languages[side]=language;
        if(side==source) screenshotSourceLanguage=null;
        currentResult=false;
        if(translatedSide>=0) {
            SetTexts(translatedSide==0?"":null,translatedSide==1?"":null);
            translatedSide=-1;
        }
        RefreshLabels();
        Queue(side!=source||language==PairLanguage.Auto);
        if(side==source&&language!=PairLanguage.Auto&&CanTranslateSource()&&settings.Translation.IsConfigured)
            status.Text=ui.Get("sourceChanged");
        RememberLanguages();
    }
    void Swap() {
        SwapLanguages(true);
    }
    void SwapLanguages(bool preservePrimary) {
        CancelVoiceSend(false);
        InvalidatePending();
        if(preservePrimary) settings.PairSwapped=!settings.PairSwapped;
        var first=languages[0];
        languages[0]=languages[1];
        languages[1]=first;
        SetTexts(editors[1].Text,editors[0].Text);
        if(source>=0) source=1-source;
        if(translatedSide>=0) translatedSide=1-translatedSide;
        RefreshLabels();
        Queue();
        RememberLanguages();
    }
    void RememberLanguages() {
        int ownSide=settings.PairSwapped?1:0;
        SpeechMode.Normalize(settings,languages[0],languages[1]);
        settings.MyLanguage=languages[ownSide].Code;
        settings.OtherLanguage=languages[1-ownSide].Code;
        try { settings.Save(); }
        catch { status.Text=ui.Get("saveLanguagesFailed"); }
    }
    void Clear() {
        CancelVoiceSend(false);
        InvalidatePending();
        currentResult=false;
        source=translatedSide=-1;
        sourceFromScreenshot=false;
        screenshotSourceLanguage=null;
        sourceFromVoice=false;
        SetTexts("","");
        ShowIdle();
        UpdateActions();
        if(ContainsFocus) {
            int input=1-ResultSide;
            FocusEditor(input);
            editors[input].Focus();
        }
    }
    void Copy(int side) {
        if(!copies[side].Enabled) return;
        CancelHistoryCopy();
        romajiCopyTicket=-1;
        try {
            writeClipboard(editors[side].Text);
            panes[side].Pulse();
            status.Text=ui.Get("copied");
        } catch {
            status.Text=ui.Get("clipboardBusy");
        }
    }
    PairLanguage EditorLanguage(int side) {
        return side==source&&sourceFromScreenshot&&screenshotSourceLanguage!=null?screenshotSourceLanguage:languages[side];
    }
    internal void RestoreSetupTranslation(SetupTranslation result) {
        int input=settings.PairSwapped?1-result.Side:result.Side;
        if(languages[input]==result.From&&languages[1-input]==result.To)
            ApplyDetectedText(input,result.Original,result.Text,focusResult:false);
        UpdateActions();
    }
    void ApplyDetectedText(int side,string original,string translated,bool fromScreenshot=false,bool fromVoice=false,
        PairLanguage detectedScreenshotSource=null,VrCaptureResult screenshot=null,bool focusResult=true,bool verbatim=false) {
        InvalidateVoiceSendTicket();
        originalRevision=verbatim?revision:-1;
        SetTexts(side==0?original:translated,side==1?original:translated);
        source=side;
        translatedSide=1-side;
        currentResult=true;
        undoReplyText=null;
        sourceFromScreenshot=fromScreenshot;
        screenshotSourceLanguage=detectedScreenshotSource;
        sourceFromVoice=fromVoice;
        chatboxRevision=fromScreenshot?-1:revision;
        replyHistoryId=verbatim?vrHistory.AddOriginal(translated,original,EditorLanguage(translatedSide).Code,EditorLanguage(side).Code):screenshot==null?vrHistory.AddResult(editors[side].Text,editors[translatedSide].Text,fromScreenshot,
            EditorLanguage(side).Code,EditorLanguage(translatedSide).Code):vrHistory.AddScreenshot(screenshot,EditorLanguage(translatedSide).Code);
        ShowIdle();
        CopyResultAutomatically(translated);
        if(focusResult&&!String.IsNullOrWhiteSpace(translated)) {
            int output=translatedSide;
            FocusEditor(output);
            if(ContainsFocus&&!IsComposing()&&(editors[side].Focused||editors[output].Focused||translate.Focused||record.Focused)) {
                if(!editors[output].Focused&&editors[output].Focus()) {
                    editors[output].Select(0,0);
                    editors[output].ScrollToCaret();
                }
            }
        }
        if(Visible&&!String.IsNullOrEmpty(translated)) {
            int result=translatedSide;
            resultReveal.Run(0,1,165,v=>{
                if(!currentResult||result!=translatedSide||editors[result].IsDisposed)return;
                var theme=DesktopTheme.Current;
                var a=theme.Muted;var b=theme.Text;
                editors[result].ForeColor=Color.FromArgb((int)(a.R+(b.R-a.R)*v),(int)(a.G+(b.G-a.G)*v),(int)(a.B+(b.B-a.B)*v));
            });
        }
    }
    bool CanCopyResultAutomatically() {
        int otherSide=settings.PairSwapped?0:1;
        return currentResult&&translatedSide>=0&&settings.AutoCopy&&(settings.CopyBothDirections||translatedSide==otherSide);
    }
    void CopyResultAutomatically(string translated,string success="autoCopied") {
        romajiCopyTicket=-1;
        if(!CanCopyResultAutomatically()||String.IsNullOrWhiteSpace(translated)) return;
        if(settings.AutoCopyJapaneseRomaji&&languages[translatedSide].Code=="ja") {
            romajiCopyTicket=revision;
            if(HasRomaji(CurrentReading(translatedSide))||!Api.SupportsReading("ja",translated)) FinishAutomaticRomajiCopy();
            return;
        }
        CopyClipboardText(translated,success,"autoCopyBusy");
    }
    bool CopyClipboardText(string text,string success,string failure) {
        CancelHistoryCopy();
        try {
            writeClipboard(text);
            status.Text=ui.Get(success);
            return true;
        } catch(System.Runtime.InteropServices.ExternalException) {
            status.Text=ui.Get(failure);
            return false;
        }
    }
    void TranslateNow() {
        if(!HasSource()||IsComposing()) return;
        if(!CanTranslateSource()) {ShowIdle();return;}
        if(!settings.Translation.IsConfigured) {OpenSettings(true,ui.Get("setupTranslationUnavailable"));return;}
        if(Api.PairTooLong(editors[source].Text)) { ShowIdle(); return; }
        InvalidatePending();
        BeginTranslation();
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
        if(keyData==Keys.Escape&&historyWindow!=null) {historyWindow.Close();return true;}
        if(keyData==(Keys.Control|Keys.Oemcomma)&&!IsComposing()&&screenshotOperation==null) {
            OpenSettings();return true;
        }
        if(keyData==Keys.Escape&&!IsComposing()&&screenshotOperation!=null) {
            CancelScreenshotFromWindow();return true;
        }
        if(keyData==Keys.Escape&&!IsComposing()&&IsCurrentVrReply(vrReply)) {CancelVrReply();return true;}
        if(keyData==Keys.Escape&&!IsComposing()&&(voice!=null||pendingVoiceText!=null)) {
            CancelVoiceFromWindow();
            return true;
        }
        if(keyData==(Keys.Control|Keys.Enter)&&historyWindow==null) { TranslateNow(); return true; }
        return base.ProcessCmdKey(ref msg,keyData);
    }
    async void BeginTranslation(int autoVoiceArm=-1,bool automatic=false) {
        if(!CanTranslateSource()||!settings.Translation.IsConfigured||IsComposing()) return;
        var token=new CancellationTokenSource(TimeSpan.FromSeconds(18));
        int ticket=revision, input=source;
        var from=languages[input];
        var target=languages[1-input];
        var text=editors[input].Text;
        var fromScreenshot=sourceFromScreenshot;
        var detectedScreenshotSource=fromScreenshot?screenshotSourceLanguage:null;
        var fromVoice=sourceFromVoice;
        var snapshot=ReplySettings(!fromScreenshot);
        request=token;
        currentResult=false;
        status.Text=ui.Get("translating");
        UpdateActions();
        try {
            string result=fromScreenshot?
                await api.TranslateScreenTo(snapshot,text,target,ui,token.Token,detectedScreenshotSource):
                await api.TranslatePair(snapshot,text,from,target,ui,token.Token,fromVoice);
            if(!Current(ticket)||request!=token||from!=languages[input]||target!=languages[1-input]) return;
            token.Token.ThrowIfCancellationRequested();
            ApplyDetectedText(input,null,result,fromScreenshot,fromVoice,detectedScreenshotSource,focusResult:!automatic);
            if(fromVoice) OfferAutomaticVoice(1-input,autoVoiceArm);
        } catch(OperationCanceledException) {
            if(Current(ticket)) status.Text=ui.Get("translateTimeout");
        } catch(HttpRequestException) {
            if(Current(ticket)) status.Text=ui.Get("translateNetworkFailed");
        } catch(ApiResponseException ex) {
            if(Current(ticket)) status.Text=ex.Message;
        } catch(InvalidOperationException ex) {
            if(Current(ticket)) status.Text=ex.Message;
        } catch {
            if(Current(ticket)) status.Text=ui.Get("translateFailed");
        } finally {
            if(ReferenceEquals(request,token)) request=null;
            token.Dispose();
            if(Current(ticket)) {
                if(!currentResult) retryRevision=ticket;
                UpdateActions();
            }
        }
    }
    bool Current(int ticket) { return !IsDisposed&&!Disposing&&revision==ticket; }
    VrPanel GetVrPanel() {
        if(vrPanel==null) {
            vrPanel=new VrPanel(()=>settings,()=>ui,SnapshotVr,
                (side,speak)=>{if(speak) ToggleReadAloud(VrEditSide(side));else Copy(VrEditSide(side));},
                ToggleVrConversationRecord,DisableVrOverlay,ChooseVoiceDirection,SaveVrPlacement);
            BindWorkspace(vrPanel);
        }
        vrPanel.ListenClick=ToggleVrListening;
        vrPanel.ListenDisplayClick=CycleListenDisplay;
        vrPanel.SendClick=ticket=>SendChatbox(VrEditSide(1),ticket,false);
        vrPanel.SendVoiceClick=ticket=>SubmitVoiceSend(VrEditSide(1),ticket);
        vrPanel.AutoVoiceClick=ToggleAutoVoiceSend;
        vrPanel.ReviseClick=ToggleVrReplyRecording;
        vrPanel.UndoClick=ticket=>UndoReply(VrEditSide(1),ticket);
        vrPanel.ScreenshotReady=CanRecognizeScreenshot;
        vrPanel.TranslateCapture=TranslateVrScreenshot;
        vrPanel.SaveCaptureLanguage=SetVrCaptureLanguage;
        vrPanel.SaveCaptureInView=enabled=>{
            var next=settings.Clone();
            next.VrCaptureInView=enabled;
            next.Save();
            settings=next;
        };
        vrPanel.SaveCaptureCalibration=(device,profile)=>{
            var next=settings.Clone();
            next.SetCaptureProfile(device,profile);
            next.Save();
            settings=next;
        };
        vrPanel.SituationClick=ToggleSituationRecording;
        vrPanel.SituationClose=CloseVrSituation;
        vrPanel.AutoCopyClick=ToggleQuickCopy;
        vrPanel.AutoCopyRomajiClick=ToggleRomajiCopy;
        vrPanel.CopyRomajiClick=side=>CopyRomanization(VrEditSide(side));
        vrPanel.History=vrHistory;
        vrPanel.CopyHistoryClick=CopyHistoryEntry;
        vrPanel.ScreenshotAction=ScreenshotAction;
        vrPanel.CopyHistoryPartClick=CopyHistoryPart;
        return vrPanel;
    }
    int VrEditSide(int card) {
        int original=AutoSourceSide>=0?AutoSourceSide:source>=0?source:settings.PairSwapped?1:0;
        return card==0?original:1-original;
    }
    VrOverlayFrame SnapshotVr() {
        int top=VrEditSide(0),bottom=1-top;
        bool needsDirection=pendingVoiceText!=null;
        bool recording=voice!=null&&voice.CanStop;
        bool recordingChange=recording&&voice.Change!=null;
        bool situationVoice=voice!=null&&voice.Situation;
        int displayMode=ListenPreferences.DisplayIndex(settings.ListenDisplay);
        var heard=SelectVrListeningLine(incoming,displayMode,DateTime.Now);
        var hasHeard=listenSession!=null&&heard!=null;
        var draft=DisplayVrReply();
        var frame=new VrOverlayFrame {
            TopLabel=needsDirection?languages[0].Name(ui):ui.Get("editorSource")+" · "+languages[top].Name(ui),
            BottomLabel=needsDirection?languages[1].Name(ui):ui.Get("editorTranslation")+" · "+languages[bottom].Name(ui),
            Top=needsDirection?pendingVoiceText:editors[top].Text,Bottom=needsDirection?"":editors[bottom].Text,
            CanCopyTop=!needsDirection&&copies[top].Enabled,CanCopyBottom=!needsDirection&&copies[bottom].Enabled,
            CanReadTop=!needsDirection&&speakers[top].Visible&&speakers[top].Enabled,
            CanReadBottom=!needsDirection&&speakers[bottom].Visible&&speakers[bottom].Enabled,
            ChatboxTicket=draft==null?ChatboxTicket(bottom):-1,
            VoiceTicket=draft==null?VoiceSendTicket(bottom):-1,CanConfigureAutoVoice=HasVoiceOutput&&!VoiceSendConflict,
            SendingVoice=sending!=null&&sending.Side==bottom,AutoVoice=autoVoiceSend,
            ReviseTicket=recordingChange?voice.Change.Ticket:draft==null?ChatboxTicket(bottom):-1,
            ReviseRecording=recordingChange,CanUndo=undoReplyText!=null&&ChatboxTicket(bottom)>=0,
            CanChooseDirection=needsDirection,Recording=recording,
            Status=situationVoice?ui.Get(recording?"vrSituationRecording":"vrSituationWorking"):
                recording&&!recordingChange?"":recordingChange?ui.Get("reviseSpeak"):status.Text,
            ListenCaption=ui.Get(listenSession!=null?"listenStop":"listenTitle"),Listening=listenSession!=null,
            CaptionLines=listenSession!=null?incoming:null,CaptionGeneration=shownListenGeneration,CaptionDisplay=displayMode,
            ListenDisplay=ui.Get(ListenPreferences.DisplayKeys[displayMode]),
            HeardOriginal=hasHeard&&displayMode!=1?heard.Original:"",
            Heard=hasHeard?(displayMode!=2?heard.Translation:""):"",
            HeardSpeaker=hasHeard?ListenSpeakers.Caption(heard.Speaker,ui,heard.SpeakerAlias):"",
            ListenStatus=hasHeard?(heard.State==ListenSession.LineState.Pending?ui.Get("listenTranslating"):
                heard.State==ListenSession.LineState.Failed?ui.Get("listenLineFailed"):
                heard.State==ListenSession.LineState.Interrupted?ui.Get("listenLineInterrupted"):
                heard.State==ListenSession.LineState.NoTranslation?ui.Get("listenLineUnavailable"):""):LiveListeningStatus,
            KeepListenPair=hasHeard&&displayMode==0,
            Voice=ui.Get(recording&&!recordingChange?"stopRecording":"recordTool"),
            Situation=situationOpen?activeSituation:"",
            SituationRecording=situationVoice&&recording,SituationRecognizing=situationVoice&&!recording,
            AutoCopy=settings.AutoCopy,AutoCopyRomaji=settings.AutoCopyJapaneseRomaji,
            HasJapanese=languages[0].Code=="ja"||languages[1].Code=="ja",
            TopReading=!needsDirection&&languages[top].Code=="ja"?CurrentReading(top):null,
            BottomReading=!needsDirection&&languages[bottom].Code=="ja"?CurrentReading(bottom):null,
            ReadingRevision=readingRevision
        };
        FillConversationFrame(frame,draft);
        return frame;
    }
    void SaveVrPlacement(int hand,VrTransform offset) {
        var next=settings.Clone();
        next.VrAnchorHand=hand;
        next.VrAnchorOffset=offset;
        next.Save();
        settings=next;
    }
    void SetVrOverlay(bool enabled) {
        var next=settings.Clone();
        next.VrOverlayEnabled=enabled;
        next.Save();
        settings=next;
        if(enabled) GetVrPanel().Start();
        else if(vrPanel!=null) {CancelVrReply();vrPanel.Stop();}
        if(vrOptions!=null) vrOptions.SyncEnabled();
    }
    void DisableVrOverlay() {
        try {SetVrOverlay(false);}
        catch {vrPanel.Stop();status.Text=ui.Get("saveFailed");}
    }
    void OpenVrOptions() {
        var panel=GetVrPanel();
        try {
            using(var dialog=new VrOptions(ui,()=>settings,panel,SetVrOverlay,hand=>{
                SaveVrPlacement(hand,default(VrTransform));
                panel.InvalidatePlacement();
            },SetVrPanelScale,enabled=>{
                var next=settings.Clone();
                next.VrPanelGazeFade=enabled;next.Save();settings=next;
            },ApplyWorkspaceSettings,OpenListenSettings,()=>OpenVoiceOutput(false,true),OpenOvrAdvancedShortcuts)) {
                vrOptions=dialog;
                dialog.ShowDialog(this);
            }
        } finally {vrOptions=null;}
    }
    void SetVrPanelScale(int scale) {
        var next=settings.Clone();
        next.VrPanelScale=VrPanel.PanelScale(scale);
        next.Save();
        settings=next;
        vrPanel.RefreshSize();
    }
    void SetVrCaptureShortcut(bool enabled) {
        var next=settings.Clone();
        next.VrCaptureShortcutDisabled=!enabled;
        next.Save();
        settings=next;
    }
    void SetVrCaptureLanguage(bool translated) {
        var next=settings.Clone();
        next.VrShowCaptureTranslation=translated;
        next.Save();
        settings=next;
    }
    void OpenAppearance() {
        using(var dialog=new ThemePickerWindow(ui,settings.DesktopAppearance,SetAppearance)) dialog.ShowDialog(this);
    }
    bool SetAppearance(DesktopTheme theme) {
        var previous=DesktopTheme.Current;
        if(previous==theme) return true;
        var next=settings.Clone();
        next.DesktopAppearance=theme.Id;
        try {next.Save();}
        catch {return false;}
        settings=next;
        ApplyAppearance(theme);
        return true;
    }
    void ApplyAppearance(DesktopTheme theme) {
        var previous=DesktopTheme.Current;
        if(previous==theme) return;
        DesktopTheme.Current=theme;
        DesktopTheme.Refresh(this,previous,theme);
        theme.ApplyCaption(this);
        if(listenWindow!=null&&!listenWindow.IsDisposed) DesktopTheme.Refresh(listenWindow,previous,theme);
        if(historyWindow!=null&&!historyWindow.IsDisposed) DesktopTheme.Refresh(historyWindow,previous,theme);

        UpdateActions();
    }
    void OpenSettings() {OpenSettings(false);}
    void OpenProviderSettings() {OpenSettings(true);}
    void OpenSettings(bool provider,string setupNotice=null) {
        CloseToolsDrawer();
        CloseTranslationDrawer();
        CancelVoiceSend(false);
        InvalidatePending();
        settingsOpen=true;
        if(vrPanel!=null) vrPanel.Suspend(true);
        try {
            using(var dialog=new PairSetupWindow(settings,api,false)) {
                if(provider) dialog.SelectProviderSettings();
                if(setupNotice!=null) dialog.ShowSetupNotice(setupNotice);
                if(dialog.ShowDialog(this)==DialogResult.OK) {
                    bool languageChanged=settings.InterfaceLanguage!=dialog.Result.InterfaceLanguage;
                    bool reconnect=languageChanged||settings.ListenMode!=dialog.Result.ListenMode||
                        settings.ListenProcess!=dialog.Result.ListenProcess||settings.ListenDevice!=dialog.Result.ListenDevice||
                        settings.ListenSourceLanguage!=dialog.Result.ListenSourceLanguage||
                        settings.ListenTargetLanguage!=dialog.Result.ListenTargetLanguage||
                        settings.ListenSpeakers!=dialog.Result.ListenSpeakers||
                        Json.Write(settings.Translation)!=Json.Write(dialog.Result.Translation)||
                        Json.Write(settings.Recognition)!=Json.Write(dialog.Result.Recognition);
                    bool keepListening=listenSession!=null&&reconnect;
                    if(reconnect) StopListening();
                    if(languageChanged&&listenWindow!=null&&!listenWindow.IsDisposed) {
                        listenWindow.Dispose();
                        listenWindow=null;
                        listeningExpanded=false;
                        listenHost.Hide();
                        listenRow.Height=0;
                    }
                    if(languageChanged&&historyWindow!=null) historyWindow.Close();
                    settings=dialog.Result;
                    cachedReadAloud=null;
                    ui=new InterfaceText(settings.InterfaceLanguage);
                    ApplyAppearance(DesktopTheme.FromId(settings.DesktopAppearance));
                    RefreshLabels();
                    UpdateListening();
                    if(keepListening) {
                        if(stoppingListen==null) StartListening();
                        else restartListening=true;
                    }
                }
            }
        } finally {
            settingsOpen=false;
            if(vrPanel!=null) vrPanel.Suspend(false);
        }
        UpdateDesktopShortcuts();
        Queue();
    }
    protected override void Dispose(bool disposing) {
        if(disposing&&!resourcesDisposed) {
            resourcesDisposed=true;
            if(screenshotRegionResult!=null) screenshotRegionResult.Close();

            CancelHistoryCopy();
            sidePanels.Dispose();
            CancelVoiceSend(false);
            StopListening();
            StopListenProbe();
            if(listenWindow!=null&&!listenWindow.IsDisposed) listenWindow.Dispose();
            if(historyWindow!=null) historyWindow.Dispose();
            InvalidatePending();
            debounce.Dispose();
            resultReveal.Dispose();
            editorFocusMotion.Dispose();
            activation.Dispose();
            voiceTick.Dispose();
            if(readingWork!=null) readingWork.Cancel();
            if(vrPanel!=null) vrPanel.Dispose();
            CloseToolsDrawer();
            CloseTranslationDrawer();
            translationDrawerMotion.Dispose();
            CloseModes(true);modeMotion.Dispose();
            toolsReveal.Dispose();
            tips.Dispose();
        }
        base.Dispose(disposing);
    }

    internal class IconButton : MotionButton {
        internal bool TextOnly {get;set;}
        internal bool Borderless {get;set;}
        internal bool RecordingWave {get;set;}
        string icon;
        string caption="",subtitle="";
        internal int CaptionWidth(string title,string shortcut,bool iconShown) {
            using(var small=new Font(Font.FontFamily,8))
                return Math.Max(InterfaceCaption.Width(title,Font),InterfaceCaption.Width(shortcut,small))+
                    (iconShown?43:15)+Margin.Horizontal;
        }
        public void SetCaption(string title,string shortcut) {
            if(caption==title&&subtitle==shortcut) return;
            caption=title;subtitle=shortcut;Invalidate();
        }
        public void SetIcon(string value) {
            if(icon==value) return;
            icon=value;
            Invalidate();
        }
        public IconButton(string icon) {
            this.icon=icon;
            Dock=DockStyle.Fill;
            Font=new Font("Microsoft YaHei UI",11);
            Cursor=Cursors.Hand;
            CornerRadius=8;
            Margin=new Padding(4,3,4,5);
            FlatStyle=FlatStyle.Flat;
            BackColor=Style.Panel;
            ForeColor=Style.Text;
            FlatAppearance.BorderColor=DesktopTheme.Current.Border;
            FlatAppearance.MouseOverBackColor=DesktopTheme.Current.Highlight;
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(!Borderless) base.OnPaint(e);
            else e.Graphics.Clear(Parent==null?Style.Panel:Parent.BackColor);
            float unit=Math.Min(1.55f,Math.Max(.85f,Font.Height/19f));
            var g=e.Graphics;
            var state=g.Save();
            try {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TranslateTransform(caption.Length==0?Width/2f:18,Height/2f);
                g.ScaleTransform(unit,unit);
                using(var pen=new Pen(Enabled?ForeColor:DesktopTheme.Current.Disabled,1.55f) {
                    StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round
                }) {
                    if(!TextOnly&&RecordingWave&&MotionTween.Enabled) {
                        for(int i=0;i<5;i++) {
                            float h=3+(float)(3*(1+Math.Sin(Environment.TickCount*.011+i*1.45)));
                            g.DrawLine(pen,-7+i*3.5f,-h,-7+i*3.5f,h);
                        }
                    } else if(!TextOnly) UiGlyph.Draw(g,pen,icon);
                }
            } finally { g.Restore(state); }
            if(caption.Length==0) return;
            int left=TextOnly?6:34;
            var alignment=TextOnly?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left;
            var labelArea=new Rectangle(left,0,Math.Max(0,Width-left-7),subtitle.Length==0?Height:Height-15);
            InterfaceCaption.Draw(g,caption,Font,labelArea,Enabled?ForeColor:DesktopTheme.Current.Disabled,alignment);
            if(subtitle.Length!=0) {
                using(var small=new Font(Font.FontFamily,8))
                    InterfaceCaption.Draw(g,subtitle,small,new Rectangle(left,Height-19,Math.Max(0,Width-left-5),16),Style.Muted,alignment);
            }
        }
    }
}
internal static class UiGlyph {
        internal static void Draw(Graphics g,Pen pen,string icon) {
            switch(icon) {
                case "keyboard":
                    g.DrawRectangle(pen,-8,-5,16,10);
                    g.DrawLine(pen,-4,2,4,2);
                    g.DrawLine(pen,-5,-2,-4,-2);g.DrawLine(pen,-1,-2,0,-2);g.DrawLine(pen,3,-2,4,-2);
                    break;
                case "controller":
                    using(var shell=new GraphicsPath()) {
                        shell.AddBezier(-5,0,-10,-2,-8,-9,-1,-9);
                        shell.AddBezier(-1,-9,6,-10,9,-5,6,0);
                        shell.AddBezier(6,0,4,2,2,3,2,7);
                        shell.AddBezier(2,7,1,11,-5,10,-5,6);
                        shell.AddBezier(-5,6,-5,3,-3,2,-5,0);
                        shell.CloseFigure();
                        g.DrawPath(pen,shell);
                    }
                    g.DrawEllipse(pen,-4,-6,4,4);g.DrawEllipse(pen,2,-7,1,1);
                    g.DrawEllipse(pen,4,-4,1,1);g.DrawLine(pen,2,1,3,2);
                    break;
                case "copy":
                    g.DrawRectangle(pen,-3,-4,10,11);
                    g.DrawLines(pen,new[]{new Point(-6,4),new Point(-6,-7),new Point(4,-7)});
                    break;
                case "copySource":
                case "copyTranslation":
                    g.DrawLines(pen,new[]{new Point(-4,6),new Point(-7,6),new Point(-7,-7),new Point(5,-7),new Point(5,-5)});
                    g.DrawRectangle(pen,-4,-4,12,12);
                    if(icon=="copySource") {
                        g.DrawLine(pen,-1,0,5,0);g.DrawLine(pen,-1,4,5,4);
                    } else {
                        g.DrawLine(pen,-1,2,5,2);
                        g.DrawLines(pen,new[]{new Point(2,-1),new Point(5,2),new Point(2,5)});
                    }
                    break;
                case "romaji":
                    g.DrawLines(pen,new[]{new Point(-8,5),new Point(-4,-6),new Point(0,5)});
                    g.DrawLine(pen,-6,1,-2,1);
                    g.DrawEllipse(pen,2,-1,6,6);
                    g.DrawLine(pen,8,-1,8,5);
                    break;
                case "send":
                    g.DrawPolygon(pen,new[]{new Point(-8,-5),new Point(8,0),new Point(-8,6),new Point(-4,0)});
                    g.DrawLine(pen,-4,0,4,0);
                    break;
                case "voiceSend":
                    g.DrawLine(pen,-8,-2,-8,2);
                    g.DrawLine(pen,-4,-6,-4,6);
                    g.DrawLine(pen,0,-3,0,3);
                    g.DrawLine(pen,3,0,9,0);
                    g.DrawLines(pen,new[]{new Point(6,-3),new Point(9,0),new Point(6,3)});
                    break;
                case "voiceAuto":
                    g.DrawArc(pen,-7,-7,14,14,35,230);
                    g.DrawLines(pen,new[]{new Point(3,-9),new Point(3,-5),new Point(7,-5)});
                    g.DrawLines(pen,new[]{new Point(-2,-3),new Point(2,0),new Point(-2,3),new Point(-2,-3)});
                    break;
                case "editDraft":
                    g.DrawLines(pen,new[]{new Point(-7,7),new Point(-5,1),new Point(4,-8),new Point(8,-4),new Point(-1,5),new Point(-7,7)});
                    break;
                case "undo":
                    g.DrawLines(pen,new[]{new Point(-2,-7),new Point(-8,-1),new Point(-2,5)});
                    g.DrawArc(pen,-7,-2,15,14,230,160);
                    break;
                case "conditions":
                    g.DrawLines(pen,new[]{new Point(-8,-5),new Point(-5,-2),new Point(-1,-7)});
                    g.DrawLines(pen,new[]{new Point(-8,4),new Point(-5,7),new Point(-1,2)});
                    g.DrawLine(pen,3,-4,8,-4);g.DrawLine(pen,3,5,8,5);
                    break;
                case "glossary":
                    g.DrawLines(pen,new[]{new Point(0,-6),new Point(-7,-7),new Point(-7,5),new Point(0,7),
                        new Point(7,5),new Point(7,-7),new Point(0,-6),new Point(0,7)});
                    g.DrawLine(pen,2,-2,5,-3);g.DrawLine(pen,2,1,5,0);
                    break;
                case "swap":
                    g.DrawLines(pen,new[]{new Point(-8,-3),new Point(8,-3),new Point(4,-7)});
                    g.DrawLines(pen,new[]{new Point(8,3),new Point(-8,3),new Point(-4,7)});
                    break;
                case "clear":
                    g.DrawLine(pen,-5,-5,5,5);
                    g.DrawLine(pen,5,-5,-5,5);
                    break;
                case "situation":
                    g.DrawRectangle(pen,-7,-6,14,12);
                    g.DrawLine(pen,-4,-2,4,-2);g.DrawLine(pen,-4,2,2,2);
                    break;
                case "optionsUp":
                case "optionsDown":
                    g.DrawLines(pen,icon=="optionsUp"?new[]{new Point(-6,2),new Point(0,-4),new Point(6,2)}:
                        new[]{new Point(-6,-2),new Point(0,4),new Point(6,-2)});
                    break;
                case "optionsLeft":
                case "optionsRight":
                    int direction=icon=="optionsLeft"?-1:1;
                    g.DrawLines(pen,new[]{new Point(-direction*2,-6),new Point(direction*4,0),new Point(-direction*2,6)});
                    break;
                case "drawerOpen":
                case "drawer":
                    g.DrawRectangle(pen,-8,-7,16,14);
                    g.DrawLine(pen,-2,-7,-2,7);
                    if(icon=="drawerOpen") g.DrawLines(pen,new[]{new Point(5,-3),new Point(2,0),new Point(5,3)});
                    else g.DrawLines(pen,new[]{new Point(1,-3),new Point(4,0),new Point(1,3)});
                    break;
                case "settings":
                    g.DrawLine(pen,-8,-5,8,-5);
                    g.DrawLine(pen,-8,0,8,0);
                    g.DrawLine(pen,-8,5,8,5);
                    g.DrawLine(pen,-3,-7,-3,-3);
                    g.DrawLine(pen,3,-2,3,2);
                    g.DrawLine(pen,-1,3,-1,7);
                    break;
                case "appearance":
                    g.DrawEllipse(pen,-8,-7,16,14);
                    g.DrawLine(pen,0,-6,0,6);
                    g.DrawLine(pen,2,-4,5,-4);
                    g.DrawLine(pen,2,0,6,0);
                    g.DrawLine(pen,2,4,5,4);
                    break;
                case "microphone":
                    g.DrawLines(pen,new[]{new Point(-3,1),new Point(-3,-6),new Point(3,-6),new Point(3,1)});
                    g.DrawArc(pen,-3,-2,6,6,0,180);
                    g.DrawArc(pen,-6,-5,12,12,0,180);
                    g.DrawLine(pen,0,7,0,10);
                    g.DrawLine(pen,-3,10,3,10);
                    break;
                case "stop":
                    g.DrawRectangle(pen,-5,-5,10,10);
                    break;
                case "read":
                    using(var fill=new SolidBrush(pen.Color))
                        g.FillPolygon(fill,new[]{new Point(-9,-3),new Point(-5,-3),new Point(0,-7),
                            new Point(0,7),new Point(-5,3),new Point(-9,3)});
                    g.DrawArc(pen,-3,-4,8,8,-48,96);
                    g.DrawArc(pen,-4,-8,13,16,-48,96);
                    break;
                case "capture":
                case "captureRegion":
                    var saved=g.Save();
                    for(int i=0;i<4;i++) {
                        g.DrawLines(pen,new[]{new Point(-8,-3),new Point(-8,-7),new Point(-4,-7)});
                        g.RotateTransform(90);
                    }
                    g.Restore(saved);
                    if(icon=="captureRegion") using(var dotted=(Pen)pen.Clone()) {
                        dotted.DashStyle=DashStyle.Dot;
                        g.DrawRectangle(dotted,-4,-3,8,6);
                    } else g.DrawRectangle(pen,-3,-3,6,6);
                    break;
                case "history":
                    g.DrawEllipse(pen,-6,-7,14,14);
                    g.DrawLines(pen,new[]{new Point(1,-4),new Point(1,0),new Point(5,2)});
                    g.DrawLines(pen,new[]{new Point(-8,-3),new Point(-6,0),new Point(-3,-2)});
                    break;
                case "shotText":
                    g.DrawRectangle(pen,-6,-8,12,16);
                    for(int y=-4;y<=4;y+=4) g.DrawLine(pen,-3,y,3,y);
                    break;
                case "shotImage":
                    g.DrawRectangle(pen,-8,-6,16,12);
                    g.DrawEllipse(pen,-5,-4,3,3);
                    g.DrawLines(pen,new[]{new Point(-7,4),new Point(-2,0),new Point(1,2),new Point(4,-1),new Point(7,3)});
                    break;
                case "shotFavorite":
                case "shotFavoriteOn":
                    var star=new[]{new Point(0,-8),new Point(2,-3),new Point(8,-2),new Point(4,2),new Point(5,7),
                        new Point(0,4),new Point(-5,7),new Point(-4,2),new Point(-8,-2),new Point(-2,-3)};
                    if(icon=="shotFavoriteOn") using(var ink=new SolidBrush(pen.Color)) g.FillPolygon(ink,star);
                    g.DrawPolygon(pen,star);
                    break;
                case "shotSave":
                    g.DrawLine(pen,0,-8,0,2);
                    g.DrawLines(pen,new[]{new Point(-4,-2),new Point(0,2),new Point(4,-2)});
                    g.DrawLines(pen,new[]{new Point(-7,1),new Point(-7,6),new Point(7,6),new Point(7,1)});
                    break;
                case "lock":
                case "unlock":
                    g.DrawRectangle(pen,-6,-1,12,8);
                    g.DrawArc(pen,-4,-10,8,8,180,180);
                    g.DrawLine(pen,4,-6,4,-1);
                    g.DrawLine(pen,-4,-6,-4,icon=="lock"?-1:-4);
                    g.DrawLine(pen,0,2,0,4);
                    break;
                case "vr":
                    g.DrawRectangle(pen,-9,-5,18,10);
                    g.DrawEllipse(pen,-6,-2,4,4);
                    g.DrawEllipse(pen,2,-2,4,4);
                    break;
                case "listen":
                    g.DrawArc(pen,-8,-7,16,15,180,180);
                    g.DrawRectangle(pen,-8,0,4,7);
                    g.DrawRectangle(pen,4,0,4,7);
                    break;
            }
        }
}
}
