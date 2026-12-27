using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly VrcChatbox chatbox=new VrcChatbox();
    readonly ReplyTicketButton[] chatboxButtons={new ReplyTicketButton("send"),new ReplyTicketButton("send")};
    readonly ColumnStyle[] chatboxColumns={new ColumnStyle(SizeType.Absolute,0),new ColumnStyle(SizeType.Absolute,0)};
    int chatboxRevision=-1;
    bool sourceFromScreenshot,pendingDirectionFromScreenshot,chatboxDraftOpen,chatboxSubmitted;

    int ResultSide {get {return AutoSourceSide>=0?1-AutoSourceSide:translatedSide>=0?translatedSide:source>=0?1-source:settings.PairSwapped?0:1;}}

    int ChatboxTicket(int side) {
        return side>=0&&side==translatedSide&&currentResult&&chatboxRevision==revision&&
            request==null&&voice==null&&screenshotOperation==null&&!voiceOutputSetupOpen&&!chatboxDraftOpen&&!replyDialogOpen&&
            !resourcesDisposed&&!IsComposing()&&!String.IsNullOrWhiteSpace(editors[side].Text)?revision:-1;
    }

    void RefreshChatboxActions() {
        for(int i=0;i<2;i++) {
            var button=chatboxButtons[i];
            bool output=i==ResultSide;
            button.Visible=output;
            button.Enabled=ChatboxTicket(i)>=0;
            var theme=DesktopTheme.Current;
            button.BackColor=button.Enabled?theme.Primary:theme.Button;
            button.ForeColor=button.Enabled?theme.OnPrimary:theme.Disabled;
            bool tooLong=button.Enabled&&VrcChatbox.Validate(VrcChatbox.Normalize(editors[i].Text))==ChatboxResult.TooLong;
            string caption=stacked?"":ui.Get(tooLong?"chatboxEditShort":"chatboxSendShort");
            int width=output?(stacked?48:Math.Max(86,button.CaptionWidth(caption,"",true))):0;
            if(chatboxColumns[i].Width!=width) chatboxColumns[i].Width=width;
            button.SetIcon(tooLong?"editDraft":"send");
            button.SetCaption(caption,"");
            string label=ui.Get(tooLong?"chatboxEditDraft":"chatboxSendTo",languages[i].Name(ui));
            string hint=tooLong?ui.Get("chatboxLimit"):ui.Get("chatboxOscHelp");
            if(button.AccessibleName!=label) button.AccessibleName=label;
            if(button.AccessibleDescription!=hint) button.AccessibleDescription=hint;
            SetTooltipText(button,label+Environment.NewLine+hint);
        }
    }

    void SendChatbox(int side,int ticket,bool desktop) {
        if(ticket<0||ChatboxTicket(side)!=ticket) return;
        string text=editors[side].Text;
        if(VrcChatbox.Validate(VrcChatbox.Normalize(text))==ChatboxResult.TooLong) {
            status.Text=ui.Get(desktop?"chatboxLimit":"chatboxVrLimit");
            if(!desktop) return;
            text=EditChatboxDraft(text,languages[side].Name(ui));
            if(text==null||ChatboxTicket(side)!=ticket) return;
        }
        switch(chatbox.Submit(text,Stopwatch.GetTimestamp())) {
            case ChatboxResult.Submitted:
                status.Text=ui.Get(chatboxSubmitted?"chatboxSubmitted":"chatboxFirstSubmit");
                chatboxSubmitted=true;
                vrHistory.MarkSent(replyHistoryId);
                break;
            case ChatboxResult.Failed: status.Text=ui.Get("chatboxFailed");break;
            case ChatboxResult.TooLong: status.Text=ui.Get("chatboxLimit");break;
            case ChatboxResult.Invalid: status.Text=ui.Get("chatboxInvalid");break;
        }
    }

    string EditChatboxDraft(string text,string language) {
        chatboxDraftOpen=true;
        try {
            using(var dialog=new Form()) {
                PairUi.StyleForm(dialog);
                dialog.Text=ui.Get("chatboxEditDraft",language);
                dialog.ClientSize=new Size(550,280);
                dialog.MinimumSize=new Size(410,270);
                dialog.StartPosition=FormStartPosition.CenterParent;
                dialog.MaximizeBox=dialog.MinimizeBox=dialog.ShowInTaskbar=false;
                var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(14),RowCount=3,ColumnCount=1};
                layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute,34));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
                dialog.Controls.Add(layout);
                var input=(InputBox)Style.Box(false,15);
                input.Text=text;input.Dock=DockStyle.Fill;input.AcceptsTab=false;
                input.AccessibleName=dialog.Text;
                layout.Controls.Add(input,0,0);
                var message=Style.Label("",10,Style.Muted);message.Dock=DockStyle.Fill;
                layout.Controls.Add(message,0,1);
                var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
                layout.Controls.Add(buttons,0,2);
                var send=PairUi.Action(ui.Get("chatboxSendShort"),()=>dialog.DialogResult=DialogResult.OK);
                var cancel=PairUi.Action(ui.Get("cancel"),()=>dialog.DialogResult=DialogResult.Cancel);
                buttons.Controls.Add(send);buttons.Controls.Add(cancel);
                dialog.CancelButton=cancel;
                Action refresh=()=>{
                    string draft=VrcChatbox.Normalize(input.Text);
                    send.Enabled=!input.Composing&&VrcChatbox.Validate(draft)==ChatboxResult.Ready;
                    message.Text=ui.Get("chatboxDraftCount",draft.Length,VrcChatbox.CharacterLimit);
                };
                input.TextChanged+=(s,e)=>refresh();
                input.CompositionStarted+=(s,e)=>refresh();
                input.CompositionEnded+=(s,e)=>refresh();
                refresh();
                return dialog.ShowDialog(this)==DialogResult.OK?input.Text:null;
            }
        } finally {chatboxDraftOpen=false;}
    }

    sealed class ReplyTicketButton : IconButton {
        internal Func<int> Ticket;
        internal Action<int> Submit;
        int? pressedTicket;
        internal ReplyTicketButton(string icon) : base(icon) {}
        protected override void OnMouseDown(MouseEventArgs e) {
            if(e.Button==MouseButtons.Left) pressedTicket=Ticket();
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            try {base.OnMouseUp(e);} finally {if(e.Button==MouseButtons.Left) pressedTicket=null;}
        }
        protected override void OnKeyDown(KeyEventArgs e) {
            if((e.KeyCode==Keys.Space||e.KeyCode==Keys.Enter)&&!pressedTicket.HasValue) pressedTicket=Ticket();
            base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e) {
            try {base.OnKeyUp(e);} finally {if(e.KeyCode==Keys.Space||e.KeyCode==Keys.Enter) pressedTicket=null;}
        }
        protected override void OnLostFocus(EventArgs e) {pressedTicket=null;base.OnLostFocus(e);}
        protected override void OnClick(EventArgs e) {
            int ticket=pressedTicket??Ticket();
            pressedTicket=null;
            Submit(ticket);
            base.OnClick(e);
        }
    }
}
}
