using System;

namespace Bing.Swashbuckle.FluentValidation.Internal;

internal sealed class RuleConstraint
{
    internal const string StringNotEmptyDescription = "Must not be null, empty, or whitespace; minLength represents the length subset only.";

    internal string PropertyPath { get; set; }
    internal bool IsCollectionElement { get; set; }
    internal Type PropertyType { get; set; }
    internal bool NotNull { get; set; }
    internal int? MinLength { get; set; }
    internal int? MaxLength { get; set; }
    internal int? MinItems { get; set; }
    internal decimal? Minimum { get; set; }
    internal decimal? Maximum { get; set; }
    internal bool ExclusiveMinimum { get; set; }
    internal bool ExclusiveMaximum { get; set; }
    internal string Pattern { get; set; }
    internal string Format { get; set; }
    internal string Description { get; set; }
}
