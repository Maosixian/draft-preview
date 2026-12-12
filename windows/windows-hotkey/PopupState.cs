using System;

namespace DraftPreviewApp {
    internal enum PopupPhase { Capture, Choosing, Generating, Preview, Failure, Applying, Complete, Closed }
    internal sealed class PopupState {
        internal PopupPhase Phase { get; private set; }
        internal string Text { get; private set; }
        internal string Mode { get; private set; }
        private int serial;
        internal void Captured() {
            if (Phase==PopupPhase.Capture) Phase=PopupPhase.Choosing;
        }
        internal int Begin(string mode) {
            if (Phase==PopupPhase.Applying || Phase==PopupPhase.Closed || Phase==PopupPhase.Complete ||
                Phase==PopupPhase.Capture) throw new InvalidOperationException("State");
            Text=null;
            Mode=mode;
            Phase=PopupPhase.Generating;
            return ++serial;
        }
        internal bool Busy(int ticket) {
            return Phase==PopupPhase.Generating && serial==ticket;
        }
        internal bool Complete(int ticket,string text) {
            if(!Busy(ticket) || String.IsNullOrWhiteSpace(text)) return false;
            Text=text;
            Phase=PopupPhase.Preview;
            return true;
        }
        internal bool Failed(int ticket) {
            if (!Busy(ticket)) return false;
            Phase=PopupPhase.Failure;
            return true;
        }
        internal bool RequestApply() {
            if (Phase!=PopupPhase.Preview || String.IsNullOrWhiteSpace(Text)) return false;
            Phase=PopupPhase.Applying;
            return true;
        }
        internal bool ResumePreview() {
            if(Phase!=PopupPhase.Applying || String.IsNullOrWhiteSpace(Text))return false;
            Phase=PopupPhase.Preview;
            return true;
        }
        internal void Applied() {
            if (Phase==PopupPhase.Applying) Phase=PopupPhase.Complete;
        }
        internal void Discard() {
            serial++;
            Text=null;
            Phase=PopupPhase.Closed;
        }
    }
}
