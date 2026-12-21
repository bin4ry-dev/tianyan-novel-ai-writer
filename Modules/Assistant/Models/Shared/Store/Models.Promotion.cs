using System;
using System.Collections.Generic;
using System.Linq;

namespace TY.Modules.Assistant.Models;

public static class ModelsPromotion
{
    public static bool ChatModel(ModelsOptions options, ModelRow row)
    {
        return row.IsEnabled
            && !row.IsRetired
            && row.Kind == ModelKind.Chat
            && options.Providers.Any(provider =>
                provider.Key == row.ProviderKey && provider.IsEnabled);
    }

    public static ModelRow? MoveToEnd(ModelsOptions options, string providerKey, string modelId)
    {
        int index = options.Models.FindIndex(row =>
            row.ProviderKey == providerKey && row.Id == modelId);

        if (index < 0)
        {
            return null;
        }

        ModelRow row = options.Models[index];
        options.Models.RemoveAt(index);
        options.Models.Add(row);

        return row;
    }

    public static ModelReference Copy(ModelReference? value)
    {
        return value is null
            ? new ModelReference()
            : new ModelReference
            {
                ProviderKey = value.ProviderKey,
                ModelId = value.ModelId
            };
    }

    public static bool SameReference(ModelReference? left, ModelReference? right)
    {
        return left is not null
            && right is not null
            && left.ProviderKey == right.ProviderKey
            && left.ModelId == right.ModelId;
    }

    public static bool Same(ModelAssignment? current, ModelAssignment next)
    {
        return current is not null
            && current.Primary.ProviderKey == next.Primary.ProviderKey
            && current.Primary.ModelId == next.Primary.ModelId
            && current.Fallback.ProviderKey == next.Fallback.ProviderKey
            && current.Fallback.ModelId == next.Fallback.ModelId;
    }

    public static string Owner(Dictionary<string, string> owners, string providerKey)
    {
        if (owners.TryGetValue(providerKey, out string? title))
        {
            return title;
        }

        return ModelProviders.Find(providerKey)?.Title ?? providerKey;
    }

    public static void Promote(ModelsOptions options, ModelRow row)
    {
        ModelReference latest = new()
        {
            ProviderKey = row.ProviderKey,
            ModelId = row.Id
        };

        List<ModelAssignment> assignments = [];
        bool chatFound = false;
        bool structuredFound = false;

        foreach (ModelAssignment assignment in options.Assignments)
        {
            ModelReference primary = Copy(assignment.Primary);
            ModelReference fallback = Copy(assignment.Fallback);

            if (assignment.Purpose == ModelPurpose.Chat)
            {
                chatFound = true;
                assignments.Add(new ModelAssignment
                {
                    Purpose = assignment.Purpose,
                    Primary = Copy(latest),
                    Fallback = SameReference(fallback, latest)
                        ? SameReference(primary, latest) ? new ModelReference() : primary
                        : fallback
                });
            }
            else if (assignment.Purpose == ModelPurpose.Structured)
            {
                structuredFound = true;
                assignments.Add(new ModelAssignment
                {
                    Purpose = assignment.Purpose,
                    Primary = Copy(latest),
                    Fallback = SameReference(fallback, latest)
                        ? SameReference(primary, latest) ? new ModelReference() : primary
                        : fallback
                });
            }
            else
            {
                assignments.Add(new ModelAssignment
                {
                    Purpose = assignment.Purpose,
                    Primary = primary,
                    Fallback = fallback
                });
            }
        }

        if (!chatFound)
        {
            assignments.Add(new ModelAssignment
            {
                Purpose = ModelPurpose.Chat,
                Primary = Copy(latest)
            });
        }

        if (!structuredFound)
        {
            assignments.Add(new ModelAssignment
            {
                Purpose = ModelPurpose.Structured,
                Primary = Copy(latest)
            });
        }

        options.Assignments = assignments;
    }
}
