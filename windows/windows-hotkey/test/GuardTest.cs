using System;
using DraftPreviewApp;
class GuardTest {
    static void Require(bool result, string reason) {
        if (!result) throw new Exception(reason);
    }
    static int Main() {
        const string link = "codex://threads/11111111-1111-4111-9111-111111111111";
        Require(Guard.IsLink(link), "local chat");
        Require(!Guard.IsLink(link + "?extra=yes"), "query");
        Require(!Guard.IsLink("https://example.org"), "external");
        var first = new Snapshot(new IntPtr(7), "field-A", "中文草稿", 14, "4:4");
        Require(Guard.CanApply(first, first, link, link), "same draft");
        Require(!Guard.CanApply(first, first, link, link.Replace("1", "2")), "wrong chat");
        Require(!Guard.CanApply(first, new Snapshot(new IntPtr(7), "field-A", "中文草稿", 15, "4:4"), link, link), "ABA");
        Require(!Guard.CanApply(first, new Snapshot(new IntPtr(8), "field-A", "中文草稿", 14, "4:4"), link, link), "new window");
        Require(!Guard.CanApply(first, new Snapshot(new IntPtr(7), "field-B", "中文草稿", 14, "4:4"), link, link), "new editor");
        Require(!Guard.CanApply(first, new Snapshot(new IntPtr(7), "field-A", "改过的", 14, "4:4"), link, link), "draft changed");
        Require(!Guard.CanApply(first, new Snapshot(new IntPtr(7), "field-A", "中文草稿", 14, "2:3"), link, link), "selection changed");
        Require(!Guard.IsComposer("password", "Search", "搜索", true), "password");
        Require(!Guard.IsComposer("address", "Input", "网址", false), "other input");
        Require(Guard.IsComposer("prompt-textarea", "ProseMirror", "", false), "composer");
        Require(!Guard.IsComposer("", "ProseMirror", "Find in chat", false), "search");
        Require(Guard.ReadText("正常原稿",null,"","")=="正常原稿","value source");
        Require(Guard.ReadText("", "原文第一行\r\n第二行", "", "")=="原文第一行\r\n第二行","document fallback");
        Require(Guard.ReadText(" ", "  保留空格  ", "", "")=="  保留空格  ","preserve whitespace");
        foreach(string sample in new[]{"", "\r\n", "Ask Codex", "提示文字"}) {
            bool empty=false;
            try { Guard.ReadText("",sample,"Ask Codex","提示文字"); }
            catch(InvalidOperationException error){empty=error.Message=="empty";}
            Require(empty,"empty and hint rejection");
        }
        bool rich=false;
        try {Guard.ReadText("", "结构化 \uFFFC 节点","","");}
        catch(InvalidOperationException error){rich=error.Message=="rich";}
        Require(rich,"structured data rejection");
        Console.WriteLine("Passed 22 capture and guard cases.");
        return 0;
    }
}
