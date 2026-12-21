using System.Collections.Generic;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Modules.Assistant.Prompts;

public sealed class StubPromptDomains : IPromptDomainCatalog
{
    public IReadOnlyList<PromptDomainInfo> Domains { get; } =
    [
        new PromptDomainInfo("Analysis", "拆书"),
        new PromptDomainInfo("Material", "素材"),
        new PromptDomainInfo("World", "世界观"),
        new PromptDomainInfo("Character", "角色"),
        new PromptDomainInfo("Faction", "势力"),
        new PromptDomainInfo("Place", "地点"),
        new PromptDomainInfo("Plot", "剧情"),
        new PromptDomainInfo("Outline", "大纲"),
        new PromptDomainInfo("Volume", "分卷"),
        new PromptDomainInfo("Chapter", "章节"),
        new PromptDomainInfo("Blueprint", "蓝图"),
        new PromptDomainInfo("Manuscript", "正文"),
        new PromptDomainInfo("Polish", "润色")
    ];
}
