using System;
using System.Collections.Generic;

namespace VrLanguage {
internal enum VrHistorySource { Reply, Listening, Screenshot }

internal sealed class VrHistoryEntry {
    internal readonly int Id;
    internal readonly VrHistorySource Source;
    internal readonly string Original,Translation;
    internal readonly int ListenGeneration,ListenNumber;
    internal readonly ListenSession.LineState ListenState;
    internal readonly int Speaker;
    internal readonly string SpeakerAlias;

    internal VrHistoryEntry(int id,VrHistorySource source,string original,string translation,
        int generation=0,int number=0,ListenSession.LineState state=ListenSession.LineState.Translated,int speaker=ListenSpeakers.Disabled,
        string alias="") {
        Id=id;Source=source;Original=original;Translation=translation;
        ListenGeneration=generation;ListenNumber=number;ListenState=state;Speaker=speaker;SpeakerAlias=alias;
    }
    internal VrHistoryEntry WithListeningResult(string translation,ListenSession.LineState state) {
        return new VrHistoryEntry(Id,Source,Original,translation,ListenGeneration,ListenNumber,state,Speaker,SpeakerAlias);
    }
    internal VrHistoryEntry WithSpeaker(int speaker,string alias) {
        return new VrHistoryEntry(Id,Source,Original,Translation,ListenGeneration,ListenNumber,ListenState,speaker,alias);
    }
    internal string TranslationText(InterfaceText ui) {
        if(Source!=VrHistorySource.Listening||ListenState==ListenSession.LineState.Translated) return Translation;
        return ui.Get(ListenState==ListenSession.LineState.Pending?"listenTranslating":
            ListenState==ListenSession.LineState.Interrupted?"listenLineInterrupted":
            ListenState==ListenSession.LineState.Failed?"listenLineFailed":"listenLineUnavailable");
    }
    internal string ClipboardText() {
        return (Source==VrHistorySource.Listening&&ListenState!=ListenSession.LineState.Translated)||
            String.IsNullOrWhiteSpace(Translation)?Original:Original+Environment.NewLine+Environment.NewLine+Translation;
    }
    internal string Caption(InterfaceText ui) {
        if(Source==VrHistorySource.Listening&&Speaker!=ListenSpeakers.Disabled) return ListenSpeakers.Caption(Speaker,ui,SpeakerAlias);
        return ui.Get(Source==VrHistorySource.Listening?"listenTitle":Source==VrHistorySource.Screenshot?"vrHistoryScreenshot":"vrHistoryReply");
    }
}

internal sealed class VrHistory {
    internal const int Limit=30;
    readonly List<VrHistoryEntry> entries=new List<VrHistoryEntry>(Limit);
    int nextId;
    internal int Revision {get;private set;}
    internal event Action Changed;
    internal IReadOnlyList<VrHistoryEntry> Entries {get {return entries;}}

    internal int AddResult(string original,string translation,bool fromScreenshot) {
        if(string.IsNullOrWhiteSpace(original)||string.IsNullOrWhiteSpace(translation)) return 0;
        Add(new VrHistoryEntry(++nextId,fromScreenshot?VrHistorySource.Screenshot:VrHistorySource.Reply,original,translation));
        return nextId;
    }
    internal void UpdateReply(int id,string translation) {
        int index=entries.FindIndex(item=>item.Id==id&&item.Source==VrHistorySource.Reply);
        if(index<0||entries[index].Translation==translation) return;
        var entry=entries[index];
        entries[index]=new VrHistoryEntry(entry.Id,entry.Source,entry.Original,translation);
        NotifyChanged();
    }
    internal void UpdateListening(int generation,ListenSession.Line line) {
        int index=entries.FindIndex(item=>item.Source==VrHistorySource.Listening&&
            item.ListenGeneration==generation&&item.ListenNumber==line.Number);
        if(index>=0) {
            var entry=entries[index];
            if(entry.ListenState==line.State&&entry.Translation==line.Translation) return;
            entries[index]=entry.WithListeningResult(line.Translation,line.State);
            NotifyChanged();
        } else if(line.State==ListenSession.LineState.Pending&&!string.IsNullOrWhiteSpace(line.Original)) {
            Add(new VrHistoryEntry(++nextId,VrHistorySource.Listening,line.Original,line.Translation,generation,line.Number,line.State,
                line.Speaker,line.SpeakerAlias));
        }
    }
    internal void UpdateListeningSpeaker(int generation,int number,int speaker,string alias) {
        int index=entries.FindIndex(item=>item.Source==VrHistorySource.Listening&&item.ListenGeneration==generation&&item.ListenNumber==number);
        if(index<0||entries[index].Speaker==speaker&&entries[index].SpeakerAlias==alias) return;
        entries[index]=entries[index].WithSpeaker(speaker,alias);
        NotifyChanged();
    }
    internal void SetListeningAlias(int generation,int speaker,string alias) {
        bool changed=false;
        for(int i=0;i<entries.Count;i++) {
            var entry=entries[i];
            if(entry.Source!=VrHistorySource.Listening||entry.ListenGeneration!=generation||entry.Speaker!=speaker||
                entry.SpeakerAlias==alias) continue;
            entries[i]=entry.WithSpeaker(speaker,alias);changed=true;
        }
        if(changed) NotifyChanged();
    }
    internal void InterruptListening() {
        bool changed=false;
        for(int i=0;i<entries.Count;i++) {
            var item=entries[i];
            if(item.Source!=VrHistorySource.Listening||item.ListenState!=ListenSession.LineState.Pending) continue;
            entries[i]=item.WithListeningResult("",ListenSession.LineState.Interrupted);
            changed=true;
        }
        if(changed) NotifyChanged();
    }
    void Add(VrHistoryEntry entry) {
        if(entries.Count==Limit) entries.RemoveAt(Limit-1);
        entries.Insert(0,entry);
        NotifyChanged();
    }
    void NotifyChanged() {
        Revision++;
        if(Changed!=null) Changed();
    }
}
}
