namespace OptimaFY.Core.Validation;

/// <summary>
/// Freezing a reference-data set into a definition: the resolved body, and the sets that answered nothing.
/// A non-empty <see cref="OptionResolution.MissingSets"/> means nothing may be published.
/// </summary>
public sealed record OptionResolution(
    CheckDefinitionSchema Schema,
    IReadOnlyList<string> MissingSets)
{
    public bool IsFailure => MissingSets.Count > 0;
}

/// <summary>
/// Where a published definition borrows its options from: the admin-maintained reference data. The source
/// answers with the active rows of a set, in display order, or null when the set is not known.
/// </summary>
public interface ICheckOptionSource
{
    Task<IReadOnlyList<CheckOptionSchema>?> FindOptionsAsync(
        string setCode,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Freezes every <c>optionsFrom</c> field of a body, once, at publish time. The resolver is asked once per
/// set, its options are written into the field, and the set key stays behind as provenance: a published
/// version never re-reads the master, so renaming a document type tomorrow cannot change what a form asks
/// today. Callers publish only when <see cref="OptionResolution.IsFailure"/> is false.
/// </summary>
public static class CheckOptionResolution
{
    public static OptionResolution ResolveOptions(
        this CheckDefinitionSchema schema,
        Func<string, IReadOnlyList<CheckOptionSchema>?> resolve)
    {
        if (resolve is null || !schema.NeedsOptionResolution)
        {
            return new OptionResolution(schema, []);
        }

        var answers = new Dictionary<string, IReadOnlyList<CheckOptionSchema>?>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        var fields = new List<CheckFieldSchema>(schema.Fields.Count);

        foreach (var field in schema.Fields)
        {
            if (!field.NeedsOptionResolution)
            {
                fields.Add(field);
                continue;
            }

            var set = field.OptionsFrom!.Trim();

            if (!answers.TryGetValue(set, out var options))
            {
                options = resolve(set);
                answers[set] = options;
            }

            if (options is not { Count: > 0 })
            {
                if (!missing.Contains(set, StringComparer.OrdinalIgnoreCase))
                {
                    missing.Add(set);
                }

                fields.Add(field);
                continue;
            }

            fields.Add(field with { Options = options, OptionsFrom = set });
        }

        return new OptionResolution(schema with { Fields = fields }, missing);
    }

    /// <summary>
    /// The async form the write paths use: the sets are read once each, so a definition naming the same set
    /// in five fields asks the source once.
    /// </summary>
    public static async Task<OptionResolution> ResolveOptionsAsync(
        this CheckDefinitionSchema schema,
        ICheckOptionSource source,
        CancellationToken cancellationToken = default)
    {
        if (source is null || !schema.NeedsOptionResolution)
        {
            return new OptionResolution(schema, []);
        }

        var answers = new Dictionary<string, IReadOnlyList<CheckOptionSchema>?>(StringComparer.OrdinalIgnoreCase);

        foreach (var set in schema.Fields
                     .Where(field => field.NeedsOptionResolution)
                     .Select(field => field.OptionsFrom!.Trim())
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            answers[set] = await source.FindOptionsAsync(set, cancellationToken);
        }

        return schema.ResolveOptions(set => answers.TryGetValue(set, out var options) ? options : null);
    }
}
