using System;
using System.Text.RegularExpressions;

namespace DraftPreviewApp {
    internal sealed class Snapshot {
        internal readonly IntPtr Window;
        internal readonly string Field;
        internal readonly string Text;
        internal readonly long Revision;
        internal readonly string Selection;
        internal Snapshot(IntPtr window, string field, string text, long revision, string selection) {
            Window = window;
            Field = field;
            Text = text;
            Revision = revision;
            Selection = selection;
        }
    }

    internal static class Guard {
        private static readonly Regex LocalChat = new Regex(
            @"\Acodex://threads/[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool IsLink(string text) {
            return text != null && LocalChat.IsMatch(text);
        }

        internal static bool IsComposer(string id, string cssClass, string label, bool password) {
            if (password) return false;
            var flags = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            if (Regex.IsMatch(label ?? "", @"(search|find in|address bar|搜索|查找|地址栏|邮箱|密码|password)", flags)) return false;
            return Regex.IsMatch(id ?? "", @"^(prompt-textarea|chat-input|composer-input|codex-composer|chat-composer)$", flags)
                || Regex.IsMatch(cssClass ?? "", @"(^|\s)(ProseMirror|codex-composer|prompt-textarea)(\s|$)",flags)
                || Regex.IsMatch(label ?? "", @"^(Ask Codex|Message Codex|Send a message to Codex|给 Codex 发送|向 Codex 提问|询问 Codex|描述任务|向 Codex 发送)", flags);
        }

        internal static string ReadText(string value,string document,string accessibleName,string help) {
            var text=value;
            if (String.IsNullOrWhiteSpace(value)) {
                text=document;
                if (String.IsNullOrWhiteSpace(text) || text.Trim()==accessibleName || text.Trim()==help)
                    throw new InvalidOperationException("empty");
            }
            if (text.Length>6000) throw new InvalidOperationException("length");
            if (text.Contains("\uFFFC") || text.Contains("plugin://") || text.Contains("mention=tab-v1"))
                throw new InvalidOperationException("rich");
            return text;
        }

        internal static bool CanApply(Snapshot before, Snapshot after, string originalLink, string checkedLink) {
            return before != null && after != null && before.Window != IntPtr.Zero &&
                before.Window == after.Window && before.Field == after.Field && before.Revision == after.Revision &&
                before.Text == after.Text && before.Selection == after.Selection &&
                IsLink(originalLink) && String.Equals(originalLink, checkedLink, StringComparison.OrdinalIgnoreCase);
        }
    }
}
