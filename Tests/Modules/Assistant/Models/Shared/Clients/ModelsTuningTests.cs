using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsTuningTests
{
    [Fact]
    public void AnEmptyKnobInheritsAndAFilledOneWins()
    {
        ModelTuning template = new() { Temperature = 0.2, TopP = 0.9, Effort = "low" };
        ModelTuning own = new() { Temperature = 1.1 };

        ModelTuning effective = own.Over(template);

        Assert.Equal(1.1, effective.Temperature);
        Assert.Equal(0.9, effective.TopP);
        Assert.Equal("low", effective.Effort);
        Assert.Null(effective.TopK);
    }

    [Fact]
    public void TheContextTierAndTheFastLaneInheritLikeEveryOtherKnob()
    {
        ModelTuning template = new() { ContextTier = 200_000, Fast = true };
        ModelTuning own = new() { ContextTier = 500_000 };

        ModelTuning effective = own.Over(template);

        Assert.Equal(500_000, effective.ContextTier);
        Assert.True(effective.Fast);

        Assert.Equal(200_000, new ModelTuning().Over(template).ContextTier);
        Assert.False(new ModelTuning { ContextTier = 200_000 }.IsEmpty);
        Assert.False(new ModelTuning { Fast = false }.IsEmpty);
    }

    [Fact]
    public void AContextTierOutsideTheAllowedRangeIsClampedNotDropped()
    {
        Assert.Equal(
            ModelsOptions.MinimumContext,
            new ModelTuning { ContextTier = 1 }.Normalized().ContextTier);

        Assert.Equal(
            ModelsOptions.MaximumContext,
            new ModelTuning { ContextTier = int.MaxValue }.Normalized().ContextTier);

        Assert.Null(new ModelTuning().Normalized().ContextTier);
    }

    [Fact]
    public void TheContextTierLadderNeverOffersMoreThanTheModelHas()
    {
        Assert.Equal([200_000], ContextTiers.For(200_000));
        Assert.Equal([200_000, 262_144], ContextTiers.For(262_144));
        Assert.Equal([128_000], ContextTiers.For(128_000));
        Assert.Equal([200_000, 356_000, 500_000, 800_000, 1_000_000], ContextTiers.For(1_000_000));
        Assert.Empty(ContextTiers.For(0));
    }

    [Fact]
    public void NumbersOutsideTheAllowedRangeAreClampedNotDropped()
    {
        ModelTuning tuning = new ModelTuning
        {
            Temperature = 9,
            TopP = -1,
            TopK = 100_000,
            FrequencyPenalty = 5,
            PresencePenalty = -5
        }.Normalized();

        Assert.Equal(ModelTuning.MaximumTemperature, tuning.Temperature);
        Assert.Equal(0, tuning.TopP);
        Assert.Equal(ModelTuning.MaximumTopK, tuning.TopK);
        Assert.Equal(ModelTuning.MaximumPenalty, tuning.FrequencyPenalty);
        Assert.Equal(ModelTuning.MinimumPenalty, tuning.PresencePenalty);
    }

    [Fact]
    public void StopSequencesAreTrimmedDedupedAndCapped()
    {
        ModelTuning tuning = new ModelTuning
        {
            StopSequences = [" 停 ", "停", string.Empty, "a", "b", "c", "d", "e", "f", "g", "h"]
        }.Normalized();

        Assert.NotNull(tuning.StopSequences);
        Assert.Equal(ModelTuning.MaximumStopSequences, tuning.StopSequences.Count);
        Assert.Equal("停", tuning.StopSequences[0]);
    }

    [Fact]
    public void AnUnknownEffortIsDroppedButTurningItOffIsKept()
    {
        Assert.Equal(string.Empty, new ModelTuning { Effort = "银河级" }.Normalized().Effort);
        Assert.Equal(ReasoningEfforts.Off, new ModelTuning { Effort = ReasoningEfforts.Off }.Normalized().Effort);
        Assert.Equal("high", new ModelTuning { Effort = "high" }.Normalized().Effort);
    }

    [Fact]
    public void AModelThatRejectsTemperatureNeverGetsOneOnTheWire()
    {
        ModelTuning tuning = new() { Temperature = 0.7, TopP = 0.9 };

        ChatOptions refuses = tuning.ToOptions(new ModelProfile { Temperature = TemperatureSupport.No });
        ChatOptions accepts = tuning.ToOptions(new ModelProfile { Temperature = TemperatureSupport.Yes });

        Assert.Null(refuses.Temperature);
        Assert.Equal(0.9f, refuses.TopP);
        Assert.Equal(0.7f, accepts.Temperature);
    }

    [Fact]
    public void ReasoningIsOnlySentToModelsThatHaveIt()
    {
        ModelTuning tuning = new() { Effort = "high", ShowThinking = true };

        Assert.Null(tuning.ToOptions(new ModelProfile()).Reasoning);

        ChatOptions options = tuning.ToOptions(new ModelProfile
        {
            Controls = [new ReasoningControl(ReasoningControlKind.Effort) { Values = ["low", "high"] }]
        });

        Assert.Equal(ReasoningEffort.High, options.Reasoning?.Effort);
        Assert.Equal(ReasoningOutput.Summary, options.Reasoning?.Output);
    }

    [Fact]
    public void TurningThinkingOffBeatsWhateverTheEffortSays()
    {
        ChatOptions options = new ModelTuning { Thinking = false, Effort = "high" }.ToOptions(new ModelProfile
        {
            Controls = [new ReasoningControl(ReasoningControlKind.Toggle)]
        });

        Assert.Equal(ReasoningEffort.None, options.Reasoning?.Effort);
    }

    [Fact]
    public void PickingOffAsTheEffortAloneTurnsThinkingOffOnBothPaths()
    {
        ModelProfile profile = new()
        {
            Controls =
            [
                new ReasoningControl(ReasoningControlKind.Toggle),
                new ReasoningControl(ReasoningControlKind.Budget) { Minimum = 1_024 }
            ]
        };

        ModelTuning tuning = new() { Effort = ReasoningEfforts.Off, ThinkingBudget = 8_192 };

        ChatOptions options = tuning.ToOptions(profile);

        Assert.Equal(ReasoningEffort.None, options.Reasoning?.Effort);
        Assert.Null(options.AdditionalProperties);
        Assert.False(tuning.ToReasoning(profile).Enabled, "enabled");
        Assert.False(tuning.ToReasoning(profile).Speaks, "speaks");
    }

    [Fact]
    public void TheTwoTiersTheOfficialEnumCannotSpellTravelAsTheirNativeName()
    {
        ChatOptions top = new ModelTuning { Effort = ReasoningEfforts.Max }.ToOptions(Graded());

        Assert.Equal(ReasoningEffort.ExtraHigh, top.Reasoning?.Effort);
        Assert.Equal(ReasoningEfforts.Max, top.AdditionalProperties?[ReasoningKeys.Effort]);

        ChatOptions floor = new ModelTuning { Effort = ReasoningEfforts.Minimal }.ToOptions(Graded());

        Assert.Equal(ReasoningEffort.Low, floor.Reasoning?.Effort);
        Assert.Equal(ReasoningEfforts.Minimal, floor.AdditionalProperties?[ReasoningKeys.Effort]);

        ChatOptions plain = new ModelTuning { Effort = ReasoningEfforts.High }.ToOptions(Graded());

        Assert.Null(plain.AdditionalProperties);
    }

    [Fact]
    public void AThinkingBudgetIsCarriedAndNeverFallsUnderWhatTheModelDemands()
    {
        ModelProfile budgeted = new()
        {
            Controls = [new ReasoningControl(ReasoningControlKind.Budget) { Minimum = 1_024 }]
        };

        Assert.True(budgeted.HasBudget);
        Assert.Equal(
            1_024,
            new ModelTuning { ThinkingBudget = 16 }.ToOptions(budgeted).AdditionalProperties?[ReasoningKeys.Budget]);
        Assert.Equal(
            8_192,
            new ModelTuning { ThinkingBudget = 8_192 }.ToOptions(budgeted).AdditionalProperties?[ReasoningKeys.Budget]);
        Assert.Null(new ModelTuning().ToOptions(budgeted).AdditionalProperties);
    }

    [Fact]
    public void TurningThinkingOffAlsoStopsTheBudgetFromGoingOut()
    {
        ChatOptions options = new ModelTuning { Thinking = false, ThinkingBudget = 8_192 }.ToOptions(new ModelProfile
        {
            Controls =
            [
                new ReasoningControl(ReasoningControlKind.Toggle),
                new ReasoningControl(ReasoningControlKind.Budget) { Minimum = 1_024 }
            ]
        });

        Assert.Null(options.AdditionalProperties);
    }

    [Fact]
    public void ABudgetInheritsAndClampsLikeEveryOtherKnob()
    {
        ModelTuning effective = new ModelTuning().Over(new ModelTuning { ThinkingBudget = 4_096 });

        Assert.Equal(4_096, effective.ThinkingBudget);
        Assert.False(new ModelTuning { ThinkingBudget = 0 }.IsEmpty);
        Assert.Equal(0, new ModelTuning { ThinkingBudget = -5 }.Normalized().ThinkingBudget);
        Assert.Equal(
            ModelsOptions.MaximumOutput,
            new ModelTuning { ThinkingBudget = int.MaxValue }.Normalized().ThinkingBudget);
    }

    [Fact]
    public void AnAbsentOutputCapFallsBackToTheModelCeilingButAFilledOneWins()
    {
        ModelProfile roomy = new() { MaxOutput = 8_192, Context = 200_000 };

        Assert.Equal(8_192, new ModelTuning().ToOptions(roomy).MaxOutputTokens);
        Assert.Equal(2_000, new ModelTuning { MaxOutputTokens = 2_000 }.ToOptions(roomy).MaxOutputTokens);
        Assert.Null(new ModelTuning().ToOptions(new ModelProfile()).MaxOutputTokens);
    }

    [Fact]
    public void TheOutputCeilingLeavesRoomForInputWhenTheWindowIsTight()
    {
        int? capped = new ModelTuning().ToOptions(new ModelProfile { MaxOutput = 8_192, Context = 4_096 })
            .MaxOutputTokens;

        Assert.NotNull(capped);
        Assert.True(capped < 4_096, "leaves room for input");
        Assert.True(capped >= ModelsOptions.MinimumOutput, "never below the floor");
    }

    private static ModelProfile Graded()
    {
        return new ModelProfile
        {
            Controls =
            [
                new ReasoningControl(ReasoningControlKind.Effort)
                {
                    Values = [ReasoningEfforts.Minimal, ReasoningEfforts.High, ReasoningEfforts.Max]
                }
            ]
        };
    }
}
