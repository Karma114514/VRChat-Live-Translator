using System;
using System.Drawing;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace VrLanguage {
internal sealed partial class PairWindow {
    readonly ReplyTicketButton[] reviseButtons={new ReplyTicketButton("editDraft"),new ReplyTicketButton("editDraft")};
    readonly ReplyTicketButton[] undoButtons={new ReplyTicketButton("undo"),new ReplyTicketButton("undo")};
    readonly ColumnStyle[] reviseColumns={new ColumnStyle(SizeType.Absolute,0),new ColumnStyle(SizeType.Absolute,0)};
    readonly ColumnStyle[] undoColumns={new ColumnStyle(SizeType.Absolute,0),new ColumnStyle(SizeType.Absolute,0)};
    bool replyDialogOpen;
    string undoReplyText;
    int replyHistoryId;

    sealed class ReplyChange {
        internal readonly int Ticket,Side;
        internal readonly string Original,Translation;
        internal readonly PairLanguage Target;
        internal readonly PairLanguage Source;
        internal readonly bool Spoken;
        internal ReplyChange(int ticket,int side,string original,string translation,PairLanguage target,PairLanguage source,bool spoken) {
            Ticket=ticket;Side=side;Original=original;Translation=translation;Target=target;Source=source;Spoken=spoken;
        }
    }

    ReplyChange BeginReplyChange(int side,int ticket) {
        if(ticket<0||ChatboxTicket(side)!=ticket) return null;
        // Revoke earlier button presses even if this attempt fails or is cancelled.
        chatboxRevision=++revision;
        return new ReplyChange(revision,side,editors[1-side].Text,editors[side].Text,languages[side],languages[1-side],sourceFromVoice);
    }

    void RefreshReplyActions() {
        for(int i=0;i<2;i++) {
            bool available=originalRevision!=revision&&ChatboxTicket(i)>=0;
            bool show=currentResult&&!sourceFromScreenshot&&i==translatedSide;
            bool showUndo=show&&undoReplyText!=null;
            var revise=reviseButtons[i];
            var undo=undoButtons[i];
            var header=revise.Parent;
            header.SuspendLayout();
            try {
                revise.Visible=show;
                undo.Visible=showUndo;
                reviseColumns[i].Width=show?(stacked?44:132):0;
                undoColumns[i].Width=showUndo?44:0;
                revise.Enabled=available;
                undo.Enabled=available&&showUndo;
                revise.SetCaption(stacked?"":ui.Get("reviseShort"),"");
            } finally {header.ResumeLayout();}
            Tooltip(revise,ui.Get("reviseTitle"));
            Tooltip(undo,ui.Get("reviseUndo"));
        }
    }

    async void OpenReplyChange(int side,int ticket) {
        var change=BeginReplyChange(side,ticket);
        if(change==null) return;
        string instruction;
        replyDialogOpen=true;
        try {
            UpdateActions();
            instruction=EditReplyInstruction();
        } finally {replyDialogOpen=false;}
        if(!Current(change.Ticket)) {
            if(!resourcesDisposed&&!Disposing&&!IsDisposed) UpdateActions();
            return;
        }
        if(instruction!=null) await ReviseReply(change,instruction,CancellationToken.None);
        else UpdateActions();
    }

    string EditReplyInstruction() {
        using(var dialog=new Form()) {
            PairUi.StyleForm(dialog);
            dialog.Text=ui.Get("reviseTitle");
            dialog.ClientSize=new Size(520,224);
            dialog.MinimumSize=new Size(440,218);
            dialog.StartPosition=FormStartPosition.CenterParent;
            dialog.ShowInTaskbar=dialog.MaximizeBox=dialog.MinimizeBox=false;
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=1,RowCount=3};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
            dialog.Controls.Add(layout);
            var hint=Style.Label(ui.Get("reviseHint"),10,Style.Muted);
            hint.Dock=DockStyle.Fill;
            layout.Controls.Add(hint,0,0);
            var input=(InputBox)Style.Box(false,14);
            input.MaxLength=PairCondition.TextLimit;input.AcceptsTab=false;input.AccessibleName=dialog.Text;
            layout.Controls.Add(PairUi.CardField(Style.Scrollable(input)),0,1);
            var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
            layout.Controls.Add(actions,0,2);
            var apply=PairUi.Action(ui.Get("reviseShort"),()=>dialog.DialogResult=DialogResult.OK);
            var cancel=PairUi.Action(ui.Get("cancel"),()=>dialog.DialogResult=DialogResult.Cancel);
            actions.Controls.AddRange(new Control[]{apply,cancel});
            dialog.CancelButton=cancel;
            dialog.AcceptButton=apply;
            Action refresh=()=>apply.Enabled=!input.Composing&&!String.IsNullOrWhiteSpace(input.Text);
            input.TextChanged+=(s,e)=>refresh();
            input.CompositionStarted+=(s,e)=>refresh();
            input.CompositionEnded+=(s,e)=>refresh();
            dialog.Shown+=(s,e)=>input.Focus();
            refresh();
            return dialog.ShowDialog(this)==DialogResult.OK?input.Text.Trim():null;
        }
    }

    async Task ReviseReply(ReplyChange change,string instruction,CancellationToken stop) {
        if(!Current(change.Ticket)||stop.IsCancellationRequested) return;
        var token=CancellationTokenSource.CreateLinkedTokenSource(stop);
        token.CancelAfter(TimeSpan.FromSeconds(18));
        request=token;
        status.Text=ui.Get("reviseWorking");
        UpdateActions();
        try {
            string result=await api.RevisePair(settings,change.Original,change.Translation,instruction,change.Target,ui,token.Token,
                change.Source,change.Spoken);
            if(!Current(change.Ticket)||stop.IsCancellationRequested) return;
            token.Token.ThrowIfCancellationRequested();
            if(result!=change.Translation) {
                undoReplyText=change.Translation;
                ApplyReplyVersion(change.Side,result,"reviseReady");
            } else status.Text=ui.Get("reviseUnchanged");
        } catch(OperationCanceledException) {
            if(Current(change.Ticket)&&!stop.IsCancellationRequested) status.Text=ui.Get("translateTimeout");
        } catch(ApiResponseException ex) {
            if(Current(change.Ticket)&&!stop.IsCancellationRequested) status.Text=ex.Message;
        } catch(ArgumentException ex) {
            if(Current(change.Ticket)&&!stop.IsCancellationRequested) status.Text=ex.Message;
        } catch(HttpRequestException) {
            if(Current(change.Ticket)&&!stop.IsCancellationRequested) status.Text=ui.Get("translateNetworkFailed");
        } catch(InvalidOperationException ex) {
            if(Current(change.Ticket)&&!stop.IsCancellationRequested) status.Text=ex.Message==ui.Get("glossaryUnapplied")?
                ex.Message:ui.Get("reviseFailed");
        } catch {
            if(Current(change.Ticket)&&!stop.IsCancellationRequested) status.Text=ui.Get("reviseFailed");
        } finally {
            if(request==token) request=null;
            token.Dispose();
            if(!resourcesDisposed&&!Disposing&&!IsDisposed) UpdateActions();
        }
    }

    void UndoReply(int side,int ticket) {
        if(undoReplyText==null||ticket<0||ChatboxTicket(side)!=ticket) return;
        var previous=undoReplyText;
        undoReplyText=null;
        ApplyReplyVersion(side,previous,"reviseUndone");
        UpdateActions();
    }

    void ApplyReplyVersion(int side,string text,string message) {
        InvalidateVoiceSendTicket();
        chatboxRevision=++revision;
        SetTexts(side==0?text:null,side==1?text:null);
        vrHistory.UpdateReply(replyHistoryId,editors[side].Text);
        status.Text=ui.Get(message);
        CopyResultAutomatically(editors[side].Text,message);
    }

    void ToggleVrReplyRecording(int ticket) {
        if(voice!=null&&voice.Change!=null) {
            if(voice.Change.Ticket==ticket) FinishRecording(voice);
            return;
        }
        int side=VrEditSide(1);
        if(ChatboxTicket(side)!=ticket||ticket<0||!VoiceReady()) return;
        var change=BeginReplyChange(side,ticket);
        if(change!=null) StartRecording(change);
    }
}
}
