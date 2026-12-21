using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Assistant.Skills;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.UI.Dialogs;

namespace TY.Tests.Modules.Assistant.Skills;

public sealed class SkillsFixture : IDisposable
{
    public SkillsFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "天衍技能测试-" + Guid.NewGuid().ToString("N"));

        Paths = new StoragePathHelper(Root, true);
        Store = new CountingJsonStore();
        Clock = new FixedClock();

        BuiltInLog = new RecordingLogger<SkillBuiltIns>();
        BuiltIns = new SkillBuiltIns(BuiltInLog);
        Options = new SkillsOptionsStore(Paths, Store);
        Library = new SkillLibrary(Paths, Store, BuiltIns, Options, Clock, new RecordingLogger<SkillLibrary>());

        PromptBuiltIns = new PromptBuiltIns(new RecordingLogger<PromptBuiltIns>());
        PromptOptions = new PromptsOptionsStore(Paths, Store);
        PromptLibrary = new PromptLibrary(
            Paths,
            Store,
            PromptBuiltIns,
            PromptOptions,
            Clock,
            new RecordingLogger<PromptLibrary>());

        Confirm = new RecordingConfirm();
        Session = new SkillsSession(Library, Options, PromptLibrary, PromptOptions);
    }

    public string Root { get; }

    public StoragePathHelper Paths { get; }

    public CountingJsonStore Store { get; }

    public FixedClock Clock { get; }

    public SkillBuiltIns BuiltIns { get; }

    public RecordingLogger<SkillBuiltIns> BuiltInLog { get; }

    public SkillsOptionsStore Options { get; }

    public SkillLibrary Library { get; }

    public PromptBuiltIns PromptBuiltIns { get; }

    public PromptsOptionsStore PromptOptions { get; }

    public PromptLibrary PromptLibrary { get; }

    public RecordingConfirm Confirm { get; }

    public SkillsSession Session { get; }

    public SkillComposer Composer()
    {
        return new SkillComposer(PromptBuiltIns.Body(SkillComposer.GlobalPromptKey), Scoped);
    }

    public string Scoped(string scope)
    {
        return string.Join(
            Environment.NewLine + Environment.NewLine,
            PromptBuiltIns.Entries
                .Where(entry => string.Equals(entry.Scope, scope, StringComparison.OrdinalIgnoreCase))
                .Select(entry => PromptBuiltIns.Body(entry.Key).Trim())
                .Where(body => body.Length > 0));
    }

    public PacksViewModel Packs()
    {
        return new PacksViewModel(Session, Confirm, new RecordingLogger<PacksViewModel>());
    }

    public WorkbenchViewModel Workbench()
    {
        return new WorkbenchViewModel(Session, new RecordingLogger<WorkbenchViewModel>());
    }

    public async Task<PromptRecord> SeedAsync(string scope, string body)
    {
        PromptRecord record = await PromptLibrary.CreateAsync("测试提示词", scope, body);

        await PromptOptions.SaveAsync(new PromptsOptions
        {
            States = [.. PromptOptions.Current.States, new PromptState { Key = record.Key, IsEnabled = true }]
        });

        return record;
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, true);
        }

        GC.SuppressFinalize(this);
    }
}
