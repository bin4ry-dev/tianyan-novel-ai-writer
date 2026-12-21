using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public static class WorkFrame
{
    public static int Volume(string? id)
    {
        return WorkIdentity.TryParse(id, WorkDomains.VolumeKey, out int number) ? number : 0;
    }

    public static bool Structural(string domainKey)
    {
        return domainKey is WorkDomains.VolumeKey or WorkDomains.ChapterKey or WorkDomains.BlueprintKey;
    }

    public static bool Valid(WorkAllocationPlan plan)
    {
        if (plan.TotalChapters <= 0
            || plan.TotalChapters > WorkIdentity.MaxNumber
            || plan.TotalVolumes <= 0
            || plan.Volumes.Count != plan.TotalVolumes)
        {
            return false;
        }

        long next = 1;

        for (int index = 0; index < plan.Volumes.Count; index++)
        {
            WorkVolumePlan row = plan.Volumes[index];

            if (row.Number != index + 1 || row.StartChapter != next || row.EndChapter < row.StartChapter)
            {
                return false;
            }

            next = (long)row.EndChapter + 1;
        }

        return next - 1 == plan.TotalChapters;
    }

    public static WorkVolumePlan? Row(WorkAllocationPlan plan, string? volumeId)
    {
        int number = Volume(volumeId);

        return Valid(plan) && number > 0 && number <= plan.Volumes.Count ? plan.Volumes[number - 1] : null;
    }

    public static bool Contains(WorkVolumePlan row, int number)
    {
        return number >= row.StartChapter && number <= row.EndChapter;
    }

    public static IReadOnlyList<int> FreeVolumes(WorkAllocationPlan plan, IEnumerable<WorkIndexEntry> volumes)
    {
        HashSet<int> taken = [.. volumes.Select(volume => Volume(volume.Id))];

        return Valid(plan) ? [.. plan.Volumes.Where(row => !taken.Contains(row.Number)).Select(row => row.Number)] : [];
    }

    public static WorkAllocationPlan Resize(WorkAllocationPlan stored, int chapters, int volumes, int locked)
    {
        if (chapters <= 0 || volumes <= 0 || volumes > chapters || chapters > WorkIdentity.MaxNumber)
        {
            return WorkAllocationPlan.None;
        }

        if (Valid(stored) && stored.TotalChapters == chapters && stored.TotalVolumes == volumes)
        {
            return stored;
        }

        if (locked > 0 && (!Valid(stored) || locked > stored.Volumes.Count || locked > volumes))
        {
            return WorkAllocationPlan.None;
        }

        List<WorkVolumePlan> rows = locked > 0 ? [.. stored.Volumes.Take(locked)] : [];
        int end = rows.Count == 0 ? 0 : rows[^1].EndChapter;
        int count = volumes - rows.Count;
        int remaining = chapters - end;

        if (count == 0 && rows.Count > 0 && remaining != 0)
        {
            WorkVolumePlan last = rows[^1];
            int length = chapters - last.StartChapter + 1;

            if (length <= 0 || length < last.Settled)
            {
                return WorkAllocationPlan.None;
            }

            rows[^1] = last with { EndChapter = chapters, Spare = length - last.Settled };

            return new WorkAllocationPlan(volumes, chapters, rows);
        }

        if (remaining < count || (count == 0 && remaining != 0))
        {
            return WorkAllocationPlan.None;
        }

        int[] lengths = count == 0
            ? []
            : WorkAllocation.Lengths(count, remaining, new WorkAllocationOptions
            {
                FirstVolumeScale = locked == 0 ? 0.85 : 1,
                LastVolumeScale = 0.90
            });

        foreach (int length in lengths)
        {
            rows.Add(new WorkVolumePlan(rows.Count + 1, end + 1, end + length, [], []) { Spare = length });
            end += length;
        }

        WorkAllocationPlan result = new(volumes, chapters, rows);

        return Valid(result) ? result : WorkAllocationPlan.None;
    }

    public static Dictionary<string, JsonElement> Fields(WorkAllocationPlan plan)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (WorkVolumePlan row in plan.Volumes)
            {
                writer.WriteStartObject();
                writer.WriteNumber("Number", row.Number);
                writer.WriteNumber("StartChapter", row.StartChapter);
                writer.WriteNumber("EndChapter", row.EndChapter);
                writer.WriteStartArray("Plots");

                foreach (string plot in row.Plots)
                {
                    writer.WriteStringValue(plot);
                }

                writer.WriteEndArray();
                writer.WriteString("ChapterQuota", WorkAllocationPlan.Quota(row.Quotas, row.Spare));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [WorkAllocationPlan.VolumesField] = JsonValues.Of(plan.TotalVolumes),
            [WorkAllocationPlan.ChaptersField] = JsonValues.Of(plan.TotalChapters),
            [WorkAllocationPlan.RowsField] = JsonValues.Parse(buffer)
        };
    }

    public static string Plot(WorkVolumePlan row, int number)
    {
        int chapter = row.StartChapter;

        foreach (WorkChapterQuota quota in row.Quotas)
        {
            if (number >= chapter && number < (long)chapter + quota.Chapters)
            {
                return quota.PlotId;
            }

            chapter += quota.Chapters;
        }

        return string.Empty;
    }
}
