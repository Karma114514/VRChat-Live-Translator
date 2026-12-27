using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal static class PairUi {
    public static ComboBox Dropdown() {
        var list=new ComboBox { Dock=DockStyle.Fill, DropDownStyle=ComboBoxStyle.DropDownList,
            BackColor=Style.Panel,ForeColor=Style.Text,FlatStyle=FlatStyle.Flat,Margin=new Padding(4,8,4,4),
            DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=25,DropDownWidth=228 };
        list.DrawItem+=(s,e)=>{
            if(e.Index<0) return;
            bool selected=(e.State&DrawItemState.Selected)!=0;
            var background=selected?DesktopTheme.Current.Highlight:Style.Panel;
            using(var brush=new SolidBrush(background)) e.Graphics.FillRectangle(brush,e.Bounds);
            var area=Rectangle.Inflate(e.Bounds,-6,0);
            string label=list.GetItemText(list.Items[e.Index]);
            InterfaceCaption.Draw(e.Graphics,label,list.Font,area,Style.Text);
            if((e.State&DrawItemState.Focus)!=0) e.DrawFocusRectangle();
        };
        list.DropDown+=(s,e)=>{
            int max=Screen.FromControl(list).WorkingArea.Width;
            int width=list.Items.Cast<object>().Select(item=>InterfaceCaption.Width(list.GetItemText(item),list.Font)).
                DefaultIfEmpty(0).Max()+SystemInformation.VerticalScrollBarWidth+20;
            list.DropDownWidth=Math.Min(max,Math.Max(list.Width,width));
        };
        return list;
    }
    static readonly PairLanguage[] interfaceLanguages=InterfaceText.Supported.Select(PairLanguage.Get).ToArray();
    public static void SetLanguages(MotionPicker list,InterfaceText ui,PairLanguage selected) {
        list.SetChoices(PairLanguage.Available.Select(language=>language.Name(ui)).ToArray(),
            Array.IndexOf(PairLanguage.Available,selected));
    }
    public static PairLanguage Selected(MotionPicker list) {
        return list.SelectedIndex<0?null:PairLanguage.Available[list.SelectedIndex];
    }
    public static void SetAppLanguages(MotionPicker list,string selectedCode) {
        list.SetChoices(interfaceLanguages.Select(language=>language.NativeName).ToArray(),
            Array.FindIndex(interfaceLanguages,language=>language.Code==selectedCode));
    }
    public static PairLanguage SelectedAppLanguage(MotionPicker list) {
        return list.SelectedIndex<0?null:interfaceLanguages[list.SelectedIndex];
    }
    public static void StyleForm(Form form) {
        form.Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        form.BackColor=Style.Background;
        form.ForeColor=Style.Text;
        form.Font=new Font("Microsoft YaHei UI",11);
        form.AutoScaleMode=AutoScaleMode.Dpi;
        form.HandleCreated+=(s,e)=>DesktopTheme.Current.ApplyCaption(form);
        if(form.FormBorderStyle!=FormBorderStyle.None) WindowReveal.Prepare(form,!(form is PairWindow));
    }
    public static Button Action(string text,Action click) {
        var button=(MotionButton)Style.Button(text,click);
        button.CornerRadius=8;
        button.UseMnemonic=false;
        button.Width=154;
        button.Height=39;
        return button;
    }
    public static Control CardField(Control input) {
        var card=new MotionCard {Dock=DockStyle.Fill,BackColor=Style.Panel,Padding=new Padding(11,8,11,8)};
        input.Dock=DockStyle.Fill;
        card.Controls.Add(input);
        return card;
    }
}

internal sealed class SetupTranslation {
    internal readonly int Side;
    internal readonly PairLanguage From,To;
    internal readonly string Original,Text;
    internal SetupTranslation(int side,PairLanguage from,PairLanguage to,string original,string text) {
        Side=side;From=from;To=to;Original=original;Text=text;
    }
}

internal sealed class PairSetupWindow : Form {
    readonly Api api;
    readonly MotionPicker appLanguage=new MotionPicker {CornerRadius=7};
    readonly MotionPicker microphone=new MotionPicker {CornerRadius=7};
    readonly TextBox key=new TextBox { UseSystemPasswordChar=true,Dock=DockStyle.Fill,
        BackColor=Style.Panel,ForeColor=Style.Text,BorderStyle=BorderStyle.None,Margin=Padding.Empty };
    readonly Label heading=Style.Label("",23,Style.Text);
    readonly Label instructions=Style.Label("",11,Style.Muted);
    readonly Label keyLabel=Style.Label("",11,Style.Text);
    readonly Label status=Style.Label("",10,Style.Muted);
    readonly Button billing;
    bool insufficientBalance;
    readonly TextBox trialInput,trialOutput;
    readonly Label trialInputLabel,trialOutputLabel;
    string trialSample="";
    readonly Button help,primary,secondary,next,back,retryProvider;
    readonly TableLayoutPanel providerPage,languagePage;
    readonly TableLayoutPanel providerFooter;
    TableLayoutPanel listenPage,microphonePage;
    Label microphoneStatus,finishStatus;
    ListenPreferences listenPreferences;
    Button finishButton,skipListen,backFromListen,microphoneNext,microphoneSkip;
    Settings onboardingDraft;
    readonly Settings carriedListen;
    readonly bool persist;
    readonly Panel pageHost=new Panel { Dock=DockStyle.Fill };
    readonly MotionTween pageMotion=new MotionTween();
    Control activePage;
    int slideOffset;
    readonly Label languageHeading=Style.Label("",23,Style.Text);
    InterfaceText ui;
    CancellationTokenSource testing;
    EndpointSettings verifiedTrialProfile;
    List<InputDevice> microphones=new List<InputDevice>();
    bool choosingLanguage,providerTested,providerFailed;

    public Settings Result { get; private set; }
    internal SetupTranslation TrialResult { get; private set; }
    public static bool NeedsOnboarding(Settings settings) {
        Uri endpoint;
        return !settings.InitialSetupSeen &&
            (!settings.Translation.IsConfigured || !EndpointSettings.TryUrl(settings.Translation.Url,out endpoint));
    }

    public PairSetupWindow(Settings initial,Api api,bool persist=true) {
        this.api=api;
        this.persist=persist;
        Result=initial.Clone();
        carriedListen=Result.Clone();
        ui=new InterfaceText(initial.InterfaceLanguage);
        PairUi.StyleForm(this);
        StartPosition=FormStartPosition.CenterScreen;
        ClientSize=new Size(690,508);
        MinimumSize=new Size(610,521);
        MaximizeBox=false;
        ShowInTaskbar=true;

        providerPage=Page(64,62,43,0,0,50,43,34,34,43,0,-1,53);
        var layout=providerPage;
        Controls.Add(pageHost);
        pageHost.SizeChanged+=(s,e)=>PositionPage();
        pageHost.Controls.Add(providerPage);
        activePage=providerPage;
        instructions.AutoSize=false;
        instructions.Dock=DockStyle.Fill;
        var guidance=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
        guidance.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        guidance.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        guidance.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        instructions.TextAlign=ContentAlignment.MiddleLeft;
        instructions.Margin=new Padding(4,0,5,0);
        billing=PairUi.Action("",()=>OpenProviderPage(BillingUrl()));
        billing.Anchor=AnchorStyles.Right;
        guidance.Controls.Add(instructions,0,0);
        guidance.Controls.Add(billing,1,0);
        layout.Controls.Add(guidance,0,1);
        layout.RowStyles[2].Height=0;
        help=PairUi.Action("",()=>OpenProviderPage("https://platform.deepseek.com/api_keys"));
        help.Width=162;
        var keyEntry=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty };
        keyEntry.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        keyEntry.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,170));
        keyEntry.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var keySurface=PairUi.CardField(key);
        keySurface.Margin=new Padding(4,6,4,6);
        keyEntry.Controls.Add(keySurface,0,0);
        keyEntry.Controls.Add(help,1,0);
        layout.Controls.Add(Field(keyLabel,keyEntry),0,5);
        layout.RowStyles[6].Height=0;
        // Key and trial text are the inputs. The response has its own read-only area.
        // Both use the app's existing text field, label and spacing treatment.
        trialInput=Style.Box(false,12);
        trialOutput=Style.Box(true,12);
        trialInputLabel=Style.Label("",10,Style.Muted);
        trialOutputLabel=Style.Label("",10,Style.Muted);
        layout.Controls.Add(TrialField(trialInputLabel,trialInput),0,7);
        layout.Controls.Add(TrialField(trialOutputLabel,trialOutput),0,8);
        layout.RowStyles[7].Height=86;
        layout.RowStyles[8].Height=83;
        layout.RowStyles[9].Height=0;
        trialInput.TextChanged+=(s,e)=>ResetProviderTrial();
        status.Dock=DockStyle.Fill;
        status.AutoSize=false;
        status.AccessibleRole=AccessibleRole.StatusBar;
        layout.Controls.Add(status,0,11);
        primary=PairUi.Action("",()=>{if(providerTested) ContinueProvider();else Save();});
        primary.BackColor=DesktopTheme.Current.Primary;
        primary.ForeColor=DesktopTheme.Current.OnPrimary;
        secondary=PairUi.Action("",ContinueProvider);
        var providerHeader=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
        providerHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        providerHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,120));
        heading.Anchor=AnchorStyles.Left;
        secondary.Width=108;
        secondary.Anchor=AnchorStyles.Right;
        providerHeader.Controls.Add(heading,0,0);
        providerHeader.Controls.Add(secondary,1,0);
        layout.Controls.Add(providerHeader,0,0);
        retryProvider=PairUi.Action("",Save);
        retryProvider.Visible=false;
        back=PairUi.Action("",()=>ShowPage(true));
        providerFooter=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=Padding.Empty};
        providerFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,159));
        providerFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        providerFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,163));
        providerFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,163));
        providerFooter.Controls.Add(back,0,0);
        providerFooter.Controls.Add(retryProvider,2,0);
        providerFooter.Controls.Add(primary,3,0);
        layout.Controls.Add(providerFooter,0,12);
        languagePage=Page(92,70,-1,53);
        languagePage.Padding=new Padding(36,24,36,15);
        languageHeading.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
        languagePage.Controls.Add(languageHeading,0,0);
        languagePage.Controls.Add(appLanguage,0,1);
        appLanguage.Margin=new Padding(5,12,5,5);
        var navigation=new FlowLayoutPanel { Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false };
        next=PairUi.Action("",()=>ShowPage(false));
        next.BackColor=primary.BackColor;
        next.ForeColor=primary.ForeColor;
        navigation.Controls.Add(next);
        languagePage.Controls.Add(navigation,0,3);

        PairUi.SetAppLanguages(appLanguage,ui.Code);
        if(ServiceRoutes.CanTestSavedPreset(Result.Translation)) {
            try {key.Text=Result.Translation.Key();}
            catch(InvalidOperationException) {}
        }
        RefreshText();
        appLanguage.SelectedIndexChanged+=(s,e)=>{
            var selected=PairUi.SelectedAppLanguage(appLanguage);
            if(selected==null) return;
            ui=new InterfaceText(selected.Code);
            RefreshText();
        };
        key.TextChanged+=(s,e)=>{
            if(testing!=null) return;
            if(insufficientBalance) SetBillingLink(false);
            verifiedTrialProfile=null;
            ResetProviderTrial();
        };
        microphone.SelectedIndexChanged+=(s,e)=>UpdateMicrophoneSetupNotice();
        Shown+=(s,e)=>appLanguage.Focus();
        FormClosing+=(s,e)=>{if(testing!=null) testing.Cancel();};
        ShowPage(true);
    }

    static TableLayoutPanel Page(params int[] heights) {
        var page=new PaintLayout { Dock=DockStyle.Fill,BackColor=Style.Background,
            Padding=new Padding(22,14,22,10),ColumnCount=1,RowCount=heights.Length };
        foreach(int height in heights)
            page.RowStyles.Add(height<0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,height));
        return page;
    }
    void ShowPage(bool first) {
        choosingLanguage=first;
        var page=first?languagePage:providerPage;
        SwitchPage(page,first?-18:18);
        AcceptButton=first?next:providerFailed?retryProvider:primary;
        if(first) appLanguage.Focus();
        else key.Focus();
    }
    void SwitchPage(Control page,int direction) {
        if(activePage!=null&&activePage!=page) {
            activePage.Visible=false;
            pageHost.Controls.Remove(activePage);
        }
        page.Visible=false;
        if(page.Parent!=pageHost) pageHost.Controls.Add(page);
        page.Dock=DockStyle.None;
        activePage=page;
        int start=Visible?direction:0;
        pageMotion.Run(start,0,230,value=>{slideOffset=(int)Math.Round(value);PositionPage();});
        page.Visible=true;
        page.BringToFront();
    }
    void ShowListenSetup(Settings nextSettings) {
        onboardingDraft=nextSettings;
        if(listenPage!=null) listenPage.Dispose();
        listenPage=Page(55,-1,38,53);
        listenPage.Controls.Add(Style.Label(ui.Get("listenSettings"),19,Style.Text),0,0);
        listenPreferences=new ListenPreferences(ui,nextSettings);
        listenPage.Controls.Add(listenPreferences,0,1);
        finishStatus=Style.Label(ListenPreferences.HasConfiguredSource(nextSettings)?"":ui.Get("setupListeningUnavailable"),10,Style.Muted);
        finishStatus.AutoSize=false;finishStatus.Dock=DockStyle.Fill;finishStatus.Margin=new Padding(4,0,4,0);
        finishStatus.TextAlign=ContentAlignment.MiddleLeft;
        listenPage.Controls.Add(finishStatus,0,2);
        var nav=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
        finishButton=PairUi.Action(ui.Get("setupStartUsing"),()=>FinishListenSetup(true));
        finishButton.BackColor=primary.BackColor;finishButton.ForeColor=primary.ForeColor;
        skipListen=PairUi.Action(ui.Get("skip"),()=>FinishListenSetup(false));
        backFromListen=PairUi.Action(ui.Get("back"),()=>{
            try {listenPreferences.Write(onboardingDraft);} catch(InvalidOperationException) {}
            ShowMicrophoneSetup(-18);
        });
        nav.Controls.AddRange(new Control[]{finishButton,skipListen,backFromListen});
        listenPage.Controls.Add(nav,0,3);
        listenPreferences.SourceAvailabilityChanged+=UpdateListeningSetupNotice;
        SwitchPage(listenPage,18);
        UpdateListeningSetupNotice();
    }
    void UpdateListeningSetupNotice() {
        bool ready=listenPreferences.SourceReady;
        finishButton.Enabled=ready;
        finishStatus.Text=ready?"":ui.Get("setupListeningUnavailable");
        AcceptButton=ready?finishButton:skipListen;
    }
    void ContinueProvider() {
        if(testing!=null||choosingLanguage) return;
        try {
            var next=onboardingDraft==null?Result.Clone():onboardingDraft.Clone();
            FillChoices(next);
            Uri endpoint;
            if(verifiedTrialProfile!=null) next.Translation=verifiedTrialProfile;
            else if(!Result.Translation.IsConfigured||!EndpointSettings.TryUrl(Result.Translation.Url,out endpoint)) {
                // Keep the entered key for correction without enabling requests on an unverified profile.
                next.Translation=new EndpointSettings{Protocol=String.IsNullOrWhiteSpace(key.Text)?"":"deepseek-pending"};
                next.Translation.SetKey(key.Text);
            }
            onboardingDraft=next;
            ShowMicrophoneSetup(18);
        } catch(InvalidOperationException ex) {status.Text=ex.Message;}
    }
    void ShowMicrophoneSetup(int direction) {
        if(microphonePage!=null) {
            microphone.Parent.Controls.Remove(microphone);
            microphonePage.Dispose();
        }
        microphonePage=Page(58,44,51,-1,53);
        microphonePage.Controls.Add(Style.Label(ui.Get("chooseMicrophone"),19,Style.Text),0,0);
        microphonePage.Controls.Add(Style.Label(ui.Get("setupMicrophoneHelp"),10,Style.Muted),0,1);
        // Recreate the page without disposing the picker that holds the current device selection.
        var row=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,123));
        row.Controls.Add(microphone,0,0);
        var refresh=PairUi.Action(ui.Get("listenRefresh"),RefreshMicrophones);refresh.Width=112;
        row.Controls.Add(refresh,1,0);
        microphone.AccessibleName=ui.Get("microphone");
        microphonePage.Controls.Add(row,0,2);
        microphoneStatus=Style.Label(ui.Get("setupRecordingUnavailable"),10,Style.Muted);
        microphonePage.Controls.Add(microphoneStatus,0,3);
        var nav=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
        microphoneNext=PairUi.Action(ui.Get("setupNext"),()=>{
            if(microphone.SelectedIndex<=0) {microphoneStatus.Text=ui.Get("setupRecordingUnavailable");return;}
            WriteMicrophone(onboardingDraft);
            ShowListenSetup(onboardingDraft);
        });
        microphoneNext.BackColor=primary.BackColor;microphoneNext.ForeColor=primary.ForeColor;
        microphoneSkip=PairUi.Action(ui.Get("skip"),()=>ShowListenSetup(onboardingDraft));
        nav.Controls.AddRange(new Control[]{microphoneNext,microphoneSkip,
            PairUi.Action(ui.Get("back"),()=>{WriteMicrophone(onboardingDraft);ShowPage(false);})});
        microphonePage.Controls.Add(nav,0,4);
        SwitchPage(microphonePage,direction);
        UpdateMicrophoneSetupNotice();
        RefreshMicrophones();
    }
    void FinishListenSetup(bool saveListen) {
        var nextSettings=onboardingDraft.Clone();
        try {
            if(saveListen) listenPreferences.Write(nextSettings,requireSource:true);
            else CopyListening(carriedListen,nextSettings);
        }
        catch(InvalidOperationException ex) {finishStatus.Text=ex.Message;return;}
        if(!Finish(nextSettings)) finishStatus.Text=ui.Get("saveFailed");
    }
    static void CopyListening(Settings source,Settings destination) {
        destination.ListenMode=source.ListenMode;
        destination.ListenProcess=source.ListenProcess;
        destination.ListenDevice=source.ListenDevice;
        destination.ListenDisplay=source.ListenDisplay;
        destination.ListenSourceLanguage=source.ListenSourceLanguage;
        destination.ListenTargetLanguage=source.ListenTargetLanguage;
        destination.ListenSpeakers=source.ListenSpeakers;
    }
    void PositionPage() {
        if(activePage!=null&&activePage.Dock==DockStyle.None)
            activePage.Bounds=new Rectangle(slideOffset,0,pageHost.ClientSize.Width,pageHost.ClientSize.Height);
    }

    static Control Field(Label label,Control field) {
        var row=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,170));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        row.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        label.Anchor=AnchorStyles.Left;
        row.Controls.Add(label,0,0);
        row.Controls.Add(field,1,0);
        return row;
    }
    static Control TrialField(Label label,TextBox field) {
        var group=new TableLayoutPanel {Dock=DockStyle.Fill,AutoSize=false,ColumnCount=1,RowCount=2,Margin=new Padding(0,0,0,8)};
        label.AutoSize=false;
        label.Dock=DockStyle.Fill;
        label.Margin=new Padding(4,0,4,0);
        label.TextAlign=ContentAlignment.MiddleLeft;
        group.RowStyles.Add(new RowStyle(SizeType.Absolute,25));
        group.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        group.Controls.Add(label,0,0);
        var scroll=Style.Scrollable(field);
        scroll.Margin=Padding.Empty;
        group.Controls.Add(PairUi.CardField(scroll),0,1);
        return group;
    }
    void ResetProviderTrial() {
        if(testing!=null) return;
        providerTested=providerFailed=false;
        TrialResult=null;
        trialOutput.Clear();
        status.Text=String.IsNullOrWhiteSpace(key.Text)?ui.Get("setupTranslationUnavailable"):"";
        UpdatePrimary();
    }
    void RefreshTrial() {
        var pair=PairLanguage.Defaults(Result,ui);
        int side=pair[1]==PairLanguage.Auto?1:0;
        trialInputLabel.Text=trialInput.AccessibleName=ui.Get("setupTrialOriginal",pair[side].Name(ui));
        trialOutputLabel.Text=trialOutput.AccessibleName=ui.Get("setupTrialResult",pair[1-side].Name(ui));
        string sample=new InterfaceText(pair[side]==PairLanguage.Auto?ui.Code:pair[side].Code).Get("setupTrialSample");
        if(trialInput.Text==trialSample) trialInput.Text=sample;
        trialSample=sample;
        ResetProviderTrial();
    }
    void RefreshText() {
        heading.Text=ui.Get("translationSetup");
        Text=Program.SetupTitle(ui);
        instructions.Text=ui.Get("setupInstructions");
        SetBillingLink(insufficientBalance);
        appLanguage.AccessibleName=ui.Get("appLanguage");
        languageHeading.Text=ui.Get("chooseAppLanguage");
        next.Text=ui.Get("continue");
        back.Text=ui.Get("back");
        retryProvider.Text=ui.Get("setupRetest");
        keyLabel.Text=key.AccessibleName=ui.Get("deepSeekKey");
        help.Text=ui.Get("getKey");
        secondary.Text=ui.Get("skip");
        RefreshTrial();
        SizeFieldLabels(new[]{keyLabel});
    }
    static void SizeFieldLabels(Label[] labels) {
        int width=170;
        foreach(var label in labels)
            width=Math.Max(width,TextRenderer.MeasureText(label.Text,label.Font).Width+14);
        foreach(var label in labels)
            ((TableLayoutPanel)label.Parent).ColumnStyles[0].Width=Math.Min(width,235);
    }
    void UpdatePrimary() {
        primary.Text=ui.Get(providerTested?"setupNext":"setupTryTranslation");
        if(retryProvider!=null) {
            int width=Math.Max(154,TextRenderer.MeasureText(primary.Text,primary.Font).Width+18);
            int retryWidth=Math.Max(154,TextRenderer.MeasureText(retryProvider.Text,retryProvider.Font).Width+18);
            providerFooter.ColumnStyles[3].Width=width+primary.Margin.Horizontal;
            providerFooter.ColumnStyles[2].Width=providerFailed?retryWidth+retryProvider.Margin.Horizontal:0;
            primary.Width=width;
            retryProvider.Width=retryWidth;
            retryProvider.Visible=providerFailed;
            if(providerFailed) retryProvider.CreateControl();
            if(activePage==providerPage) AcceptButton=providerFailed?retryProvider:primary;
            var theme=DesktopTheme.Current;
            retryProvider.BackColor=providerFailed?theme.Primary:theme.Panel;
            retryProvider.ForeColor=providerFailed?theme.OnPrimary:Style.Text;
            primary.BackColor=providerFailed?theme.Panel:theme.Primary;
            primary.ForeColor=providerFailed?Style.Text:theme.OnPrimary;
        }
    }
    string BillingUrl() {
        if(insufficientBalance) return "https://platform.deepseek.com/top_up";
        return ui.Code.StartsWith("zh-",StringComparison.Ordinal)
            ?"https://api-docs.deepseek.com/zh-cn/quick_start/pricing/"
            :"https://api-docs.deepseek.com/quick_start/pricing/";
    }
    void SetBillingLink(bool balance) {
        insufficientBalance=balance;
        billing.Text=ui.Get(balance?"setupBalance":"setupPricing");
        billing.Width=TextRenderer.MeasureText(billing.Text,billing.Font).Width+24;
    }
    void OpenProviderPage(string url) {
        try { Process.Start(new ProcessStartInfo(url){ UseShellExecute=true }); }
        catch { status.Text=ui.Get("browserFailed"); }
    }
    int microphoneScan;
    void UpdateMicrophoneSetupNotice() {
        if(microphoneStatus==null||microphoneStatus.IsDisposed) return;
        bool ready=microphone.SelectedIndex>0;
        microphoneStatus.Text=ready?"":ui.Get("setupRecordingUnavailable");
        microphoneNext.Enabled=ready;
        if(activePage==microphonePage) AcceptButton=ready?microphoneNext:microphoneSkip;
    }
    async void RefreshMicrophones() {
        int scan=++microphoneScan;
        try {
            var devices=await Task.Run((Func<List<InputDevice>>)Recorder.Devices);
            if(IsDisposed||scan!=microphoneScan) return;
            var selected=microphone.SelectedIndex>0&&microphone.SelectedIndex<=microphones.Count?
                microphones[microphone.SelectedIndex-1]:null;
            microphones=devices;
            SetMicrophoneOptions(selected,true);
            UpdateMicrophoneSetupNotice();
        } catch {
            if(!IsDisposed&&scan==microphoneScan) (microphoneStatus!=null?microphoneStatus:status).Text=ui.Get("microphoneUnavailable");
        }
    }
    void SetMicrophoneOptions(InputDevice prior=null,bool refreshed=false) {
        var draft=onboardingDraft??Result;
        var selected=prior!=null?Recorder.FindDevice(microphones,prior.Id,prior.Name):
            !refreshed&&microphone.SelectedIndex>0&&microphone.SelectedIndex<=microphones.Count?
            microphones[microphone.SelectedIndex-1]:Recorder.FindDevice(microphones,draft.DeviceId,draft.DeviceName);
        var names=new[]{ui.Get("chooseMicrophone")}.Concat(microphones.Select(device=>device.Name+"  ·  "+device.Id)).ToArray();
        microphone.SetChoices(names,selected==null?0:microphones.IndexOf(selected)+1);
    }
    void WriteMicrophone(Settings draft) {
        if(microphone.SelectedIndex<=0||microphone.SelectedIndex>microphones.Count) return;
        var device=microphones[microphone.SelectedIndex-1];
        draft.DeviceId=device.Id;
        draft.DeviceName=device.Name;
    }
    void FillChoices(Settings next) {
        next.InterfaceLanguage=ui.Code;
        next.InitialSetupSeen=true;
        var pair=PairLanguage.Defaults(Result,ui);
        next.MyLanguage=pair[0].Code;
        next.OtherLanguage=pair[1].Code;
    }
    bool Finish(Settings next) {
        try { if(persist) next.Save(); }
        catch {
            status.Text=ui.Get("saveFailed");
            return false;
        }
        Result=next;
        DialogResult=DialogResult.OK;
        Close();
        return true;
    }
    async void Save() {
        if(testing!=null||choosingLanguage) return;
        string token=key.Text.Trim();
        var next=Result.Clone();
        if(onboardingDraft!=null) CopyListening(onboardingDraft,next);
        FillChoices(next);
        if(token.Length==0&&!next.Translation.IsConfigured) {
            status.Text=ui.Get("keyOrSkip");
            key.Focus();
            return;
        }
        if(token.Length==0) {
            ContinueProvider();
            return;
        }
        string original=trialInput.Text.Trim();
        if(String.IsNullOrWhiteSpace(original)) {
            status.Text=ui.Get("setupTrialEmpty");
            trialInput.Focus();
            return;
        }
        if(Api.PairTooLong(original)) {status.Text=ui.Get("textTooLong");return;}

        var cancellation=new CancellationTokenSource(TimeSpan.FromSeconds(18));
        testing=cancellation;
        SetBillingLink(false);
        bool invalidKey=false;
        SetTesting(true);
        status.Text=ui.Get("testing");
        try {
            var profile=QuickPresets.DeepSeek(0,token);
            var sample=new Settings { Translation=profile };
            var pair=PairLanguage.Defaults(next,ui);
            int side=pair[1]==PairLanguage.Auto?1:0;
            string translated=await api.TranslatePair(sample,original,pair[side],pair[1-side],ui,cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            next.Translation=profile;
            verifiedTrialProfile=profile;
            TrialResult=new SetupTranslation(side,pair[side],pair[1-side],original,translated);
            trialOutput.Text=translated;
            providerTested=true;providerFailed=false;
            status.Text="";
        } catch(OperationCanceledException) {
            if(!IsDisposed) status.Text=ui.Get("connectionTimeout");
        } catch(HttpRequestException) {
            if(!IsDisposed) status.Text=ui.Get("deepSeekNetworkFailed");
        } catch(ApiResponseException ex) {
            if(!IsDisposed) {
                invalidKey=ex.Status==401;
                if(ex.Status==402) SetBillingLink(true);
                status.Text=invalidKey?ui.Get("setupTrialInvalidKey"):ex.Message;
            }
        } catch(InvalidOperationException ex) {
            if(!IsDisposed) status.Text=ex.Message;
        } catch {
            if(!IsDisposed) status.Text=ui.Get("connectionTestFailed");
        } finally {
            testing=null;
            cancellation.Dispose();
            if(!IsDisposed) {
                if(TrialResult==null) {providerTested=true;providerFailed=true;}
                SetTesting(false);
                UpdatePrimary();
                if(invalidKey) {key.Focus();key.SelectAll();}
                else if(providerFailed) retryProvider.Focus();
            }
        }
    }
    void SetTesting(bool busy) {
        foreach(Control control in new Control[]{appLanguage,key,trialInput,primary,secondary,back,retryProvider,microphone,help,billing})
            if(control!=null) control.Enabled=!busy;
    }
    protected override void Dispose(bool disposing) {
        if(disposing&&testing!=null) testing.Cancel();
        if(disposing) {
            pageMotion.Dispose();
            if(microphonePage!=null&&microphonePage.Parent==null) microphonePage.Dispose();
            else if(microphonePage==null) microphone.Dispose();
            if(languagePage.Parent==null) languagePage.Dispose();
            if(providerPage.Parent==null) providerPage.Dispose();
            if(listenPage!=null&&listenPage.Parent==null) listenPage.Dispose();
        }
        base.Dispose(disposing);
    }
}
}
