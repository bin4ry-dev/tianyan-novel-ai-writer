using System;
using System.IO;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.UI.Dialogs;

namespace TY.Tests.Modules.Assistant.Prompts;

public sealed class PromptsFixture : IDisposable
{
    public PromptsFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "天衍提示词测试-" + Guid.NewGuid().ToString("N"));

        Paths = new StoragePathHelper(Root, true);
        Store = new CountingJsonStore();
        BuiltIns = new PromptBuiltIns(new RecordingLogger<PromptBuiltIns>());
        Options = new PromptsOptionsStore(Paths, Store);
        Clock = new FixedClock();
        Library = new PromptLibrary(Paths, Store, BuiltIns, Options, Clock, new RecordingLogger<PromptLibrary>());
        Confirm = new RecordingConfirm();
        Session = new PromptsSession(Library, Options, new StubPromptDomains());
    }

    public string Root { get; }

    public StoragePathHelper Paths { get; }

    public CountingJsonStore Store { get; }

    public PromptBuiltIns BuiltIns { get; }

    public PromptsOptionsStore Options { get; }

    public FixedClock Clock { get; }

    public PromptLibrary Library { get; }

    public RecordingConfirm Confirm { get; }

    public PromptsSession Session { get; }

    public ListingViewModel Listing()
    {
        return new ListingViewModel(
            Session,
            Confirm,
            new RecordingLogger<ListingViewModel>());
    }

    public EditorViewModel Editor()
    {
        return new EditorViewModel(Session, new RecordingLogger<EditorViewModel>());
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
