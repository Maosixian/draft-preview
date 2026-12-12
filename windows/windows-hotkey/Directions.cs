// Generated from professional/presets.mjs by directions.mjs.
using System.Linq;
namespace DraftPreviewApp {
    internal sealed class Direction {
        internal readonly string Id, Label, Description, Group;
        internal Direction(string id,string label,string description,string group) {
            Id=id; Label=label; Description=description; Group=group;
        }
    }
    internal static class Directions {
        internal static readonly Direction[] All = {
            new Direction("auto", "智能改写", "根据当前聊天和写作规则整理草稿。", "常用"),
            new Direction("clear", "说得更清楚", "把目标、对象和限制说明白", "写清表达"),
            new Direction("short", "缩到重点", "留住事实和要求，删掉重复", "写清表达"),
            new Direction("angle", "换个角度", "从对方怎么理解来重写", "写清表达"),
            new Direction("polish", "润色口吻", "让表达自然又准确", "写清表达"),
            new Direction("audience", "改成给别人看的话", "让不同背景的读者都能理解", "写清表达"),
            new Direction("teach", "用例子讲明白", "解释做法，再给一个例子", "写清表达"),
            new Direction("prompt", "写成可复制的提示词", "下一位 AI 收到就知道怎么做", "推进工作"),
            new Direction("execute", "整理成执行任务", "把动作、交付和停止条件写清", "推进工作"),
            new Direction("deep", "补齐规格和验收", "把异常、依赖和验证也讲清", "推进工作"),
            new Direction("adapt", "适配给指定工具", "照目标平台能力组织输入", "推进工作"),
            new Direction("audit-prompt", "审查这段提示词", "找出容易让模型跑偏的地方", "推进工作"),
            new Direction("plan", "拆成行动步骤", "说明先做哪一步和为什么", "推进工作"),
            new Direction("architecture", "梳理系统方案", "厘清职责、边界和数据走向", "推进工作"),
            new Direction("reframe", "重新定义问题", "先判断我们解决的问题对不对", "分析问题"),
            new Direction("challenge", "找一个有力反例", "用反例检验原判断", "分析问题"),
            new Direction("essence", "抓住本质", "提炼不变的关键约束", "分析问题"),
            new Direction("blindspots", "查漏补缺", "看看缺什么会影响结果", "分析问题"),
            new Direction("simplify", "把复杂事讲简单", "保留关键逻辑，降低理解成本", "分析问题"),
            new Direction("redteam", "做一次对抗审查", "找可推翻的假设和薄弱边界", "分析问题"),
            new Direction("decision", "给取舍建议", "顺着目标比较不同做法", "判断与复盘"),
            new Direction("scenario", "推演几种结果", "梳理不同条件下会发生什么", "判断与复盘"),
            new Direction("premortem", "预演失败", "从可能失败倒推怎么预防", "判断与复盘"),
            new Direction("evaluate", "设计评估标准", "写清怎么判断做到了", "判断与复盘"),
            new Direction("retro", "复盘怎么改进", "区分结果、原因和后续改法", "判断与复盘"),
            new Direction("knowledge", "整理成知识卡", "把做法整理成以后能复用的记录", "判断与复盘"),
        };
        internal static readonly string[] Favorites = {"auto", "short", "deep", "plan", "blindspots"};
        internal static Direction Find(string id) { return All.First(x=>x.Id==id); }
    }
}
