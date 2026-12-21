namespace TY.Modules.Works;

public static class WorkLedgerThresholds
{
    public const int FieldCeiling = 240;

    public const int CriticalPerChapter = 3;

    public const int TrustDeltaPerChapter = 30;

    public const int OverdueGraceChapters = 0;

    public const int DanglingChapters = 30;

    public const int WordCountFloorPercent = 62;

    public const int WordCountCeilingPercent = 138;

    public const double WordCountFloor = WordCountFloorPercent / 100d;

    public const double WordCountCeiling = WordCountCeilingPercent / 100d;

    public const double OpeningRepeat = 0.4;

    public const double ParagraphRepeat = 0.6;

    public const int PolishFloorPercent = 93;

    public const int PolishCeilingPercent = 107;

    public const double PolishFloor = PolishFloorPercent / 100d;

    public const double PolishCeiling = PolishCeilingPercent / 100d;

    public const int PolishGuardChars = 200;

    public static int WordFloor(int target)
    {
        return Bound(target, WordCountFloorPercent);
    }

    public static int WordCeiling(int target)
    {
        return Bound(target, WordCountCeilingPercent);
    }

    public static int PolishWordFloor(int original)
    {
        return Bound(original, PolishFloorPercent);
    }

    public static int PolishWordCeiling(int original)
    {
        return Bound(original, PolishCeilingPercent);
    }

    public static int Bound(int basis, int percent)
    {
        return basis <= 0 ? 0 : (int)System.Math.Round(basis * percent / 100d, System.MidpointRounding.AwayFromZero);
    }

    public const double HalfRepeat = 0.5;

    public const int MissedReportVolumes = 5;

    public const int RewriteRounds = 2;

    public const int PolishRounds = 1;

    public const int StructuredRounds = 2;

    public const int RewriteIssues = 5;

    public const int TrimEntityHistory = 30;

    public const int TrimPartitionRows = 2000;

    public const int LedgerRecentChapters = 30;

    public const int LedgerPinnedRows = 12;

    public const int HistoryReserve = 2;

    public const int ChapterEstimate = 4000;

    public const int SummaryOpening = 200;

    public const int SummaryCeiling = 1500;

    public const int SummaryChapters = 30;

    public const int SummaryAnchorStep = 8;

    public const int SummaryAnchorCeiling = 100;

    public const int MilestoneNote = 800;

    public const int MilestoneCeiling = 20000;

    public const int MilestoneVolumes = 12;

    public const int MilestoneVolumesLean = 3;

    public const int ArchiveVolumes = 8;

    public const int ArchiveVolumesLean = 2;

    public const int SummaryChaptersLean = 10;

    public const int MemorySummaryChars = 8000;

    public const int MemoryMilestoneChars = 4000;

    public const int MemoryHighlightChars = 4000;

    public const int MemoryArchiveChars = 4000;

    public const int RecallForeshadowChapters = 2;

    public const int RecallCharacterChapters = 1;

    public const int RecallGeneralChapters = 2;

    public static int RecallChapters =>
        RecallForeshadowChapters + RecallCharacterChapters + RecallGeneralChapters;

    public const int RecallQueryChars = 400;

    public const int RecallExcerpt = 500;

    public const int FirstSightEntries = 3;

    public const int FirstSightExcerpt = 500;

    public const int DesignCharacters = 30;

    public const int DesignFactions = 20;

    public const int DesignPlaces = 30;

    public const int DesignPlots = 20;

    public const int DesignRules = 10;

    public const int DesignCharactersLean = 15;

    public const int DesignFactionsLean = 10;

    public const int DesignPlacesLean = 15;

    public const int DesignPlotsLean = 10;

    public const int DesignRulesLean = 3;

    public const int DesignMaterials = 3;

    public const int Blueprints = 20;

    public const int ReferenceCeiling = 40;

    public const float DuplicateSimilarity = 0.9f;

    public const int SkeletonRows = 12;

    public const int ChunkChars = 500;

    public const int ChunkOverlap = 50;

    public const int ChunkFloor = 120;

    public const int CoarseChapters = 30;

    public const int RrfConstant = 60;

    public static int Design(string domainKey)
    {
        return domainKey switch
        {
            WorkDomains.CharacterKey => DesignCharacters,
            WorkDomains.FactionKey => DesignFactions,
            WorkDomains.PlaceKey => DesignPlaces,
            WorkDomains.PlotKey => DesignPlots,
            WorkDomains.WorldKey => DesignRules,
            WorkDomains.MaterialKey => DesignMaterials,
            _ => DesignPlots
        };
    }

    public static int DesignTrimmed(string domainKey)
    {
        return domainKey switch
        {
            WorkDomains.CharacterKey => DesignCharactersLean,
            WorkDomains.FactionKey => DesignFactionsLean,
            WorkDomains.PlaceKey => DesignPlacesLean,
            WorkDomains.PlotKey => DesignPlotsLean,
            WorkDomains.WorldKey => DesignRulesLean,
            WorkDomains.MaterialKey => 0,
            _ => DesignPlotsLean
        };
    }
}
