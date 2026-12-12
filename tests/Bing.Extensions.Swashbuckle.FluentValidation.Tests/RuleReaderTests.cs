using Bing.Swashbuckle.FluentValidation.Internal;
using FluentValidation;
using Xunit;

namespace Bing.Extensions.Swashbuckle.FluentValidation.Tests;

public class RuleReaderTests
{
    [Fact]
    public void Reads_supported_scalar_and_collection_constraints_from_public_metadata()
    {
        var constraints = Read(new ConstraintValidator(), out var diagnostics);

        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Name) && x.NotNull);
        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Name) && x.MinLength == 1 &&
            x.Description == RuleConstraint.StringNotEmptyDescription);
        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Name) && x.MinLength == 2 && x.MaxLength == 12);
        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Age) && x.Minimum == 3 && x.ExclusiveMinimum);
        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Age) && x.Maximum == 100 && !x.ExclusiveMaximum);
        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Quantity) && x.Minimum == 1 && x.Maximum == 20);
        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Score) && x.Minimum == 0.1m && x.Maximum == 9.9m && x.ExclusiveMinimum && x.ExclusiveMaximum);
        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Tags) && x.MinItems == 1 && !x.IsCollectionElement);
        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Tags) && x.MinLength == 1 && x.IsCollectionElement && x.PropertyType == typeof(string));
        Assert.Contains(constraints, x => x.PropertyPath == "Details.Code" && x.MinLength == 1 && x.PropertyType == typeof(string));
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void Does_not_project_numeric_not_empty_as_a_minimum()
    {
        var constraints = Read(new NumericNotEmptyValidator(), out var diagnostics);

        Assert.Empty(constraints);
        Assert.Contains(diagnostics, x => x.Code == "UNSUPPORTED_RULE" && x.Member == nameof(ConstraintModel.Age));
    }

    [Fact]
    public void Not_null_on_non_nullable_value_types_is_ignored_without_marking_the_field_required()
    {
        var constraints = Read(new NonNullableNotNullValidator(), out var diagnostics);

        Assert.Empty(constraints);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void Email_is_opt_in_and_regex_is_limited_to_ascii_patterns()
    {
        var validator = new FormatValidator();

        var defaultConstraints = Read(validator, out var defaultDiagnostics);
        Assert.DoesNotContain(defaultConstraints, x => x.Format == "email");
        Assert.Contains(defaultDiagnostics, x => x.Code == "REGEX_METADATA" && x.Member == nameof(FormatModel.UnicodeCode));

        var optedInDiagnostics = new List<Diagnostic>();
        var optedIn = RuleReader.Read(validator, Array.Empty<string>(), true, true,
            (code, member) => optedInDiagnostics.Add(new Diagnostic(code, member)),
            member => member == nameof(FormatModel.Code) ? "^[A-Z0-9_-]+$" : null);
        Assert.Contains(optedIn, x => x.PropertyPath == nameof(FormatModel.Email) && x.Format == "email");
        Assert.Contains(optedIn, x => x.PropertyPath == nameof(FormatModel.Code) && x.Pattern == "^[A-Z0-9_-]+$");
        Assert.DoesNotContain(optedIn, x => x.PropertyPath == nameof(FormatModel.UnicodeCode));
        Assert.DoesNotContain(optedIn, x => x.PropertyPath == nameof(FormatModel.PlatformSpecificCode));
        Assert.Contains(optedInDiagnostics, x => x.Code == "REGEX_METADATA" && x.Member == nameof(FormatModel.UnicodeCode));
        Assert.Contains(optedInDiagnostics, x => x.Code == "REGEX_METADATA" && x.Member == nameof(FormatModel.PlatformSpecificCode));
    }

    [Fact]
    public void One_sided_lengths_nullability_and_dynamic_limits_keep_their_semantics()
    {
        var validator = new InlineValidator<ConstraintModel>();
        validator.RuleFor(x => x.Name).NotEmpty().MinimumLength(4);
        validator.RuleFor(x => x.Tags).NotEmpty();
        var calls = 0;
        validator.RuleFor(x => x.Details.Code).Length(_ => { calls++; return 1; }, _ => { calls++; return 8; });
        var constraints = Read(validator, out var diagnostics);
        Assert.Contains(constraints, x => x.PropertyPath == "Name" && x.NotNull);
        Assert.Contains(constraints, x => x.PropertyPath == "Tags" && x.NotNull);
        Assert.Contains(constraints, x => x.PropertyPath == "Name" && x.MinLength == 4 && x.MaxLength == null);
        Assert.DoesNotContain(constraints, x => x.PropertyPath == "Details.Code");
        Assert.Contains(diagnostics, x => x.Code == "UNSUPPORTED_RULE");
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Regex_flags_are_not_inferred_from_expression_text()
    {
        var validator = new InlineValidator<FormatModel>();
        validator.RuleFor(x => x.Code).Matches("^[A-Z]+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.Empty(Read(validator, out var diagnostics));
        Assert.Contains(diagnostics, x => x.Code == "REGEX_METADATA");
        Assert.False(RuleReader.IsSimpleAsciiPattern(@"\d+"));
        Assert.False(RuleReader.IsSimpleAsciiPattern(".+"));
    }

    [Fact]
    public void Applies_named_and_default_ruleset_selection_without_running_rules()
    {
        var validator = new RuleSetValidator();
        var defaultOnly = Read(validator, out _, Array.Empty<string>(), includeDefaultRules: true);
        var namedOnly = Read(validator, out _, new[] { "Create" }, includeDefaultRules: false);
        var combined = Read(validator, out _, new[] { "Create" }, includeDefaultRules: true);

        Assert.Contains(defaultOnly, x => x.PropertyPath == nameof(ConstraintModel.Name));
        Assert.DoesNotContain(defaultOnly, x => x.PropertyPath == nameof(ConstraintModel.Age));
        Assert.Contains(namedOnly, x => x.PropertyPath == nameof(ConstraintModel.Age));
        Assert.DoesNotContain(namedOnly, x => x.PropertyPath == nameof(ConstraintModel.Name));
        Assert.Contains(combined, x => x.PropertyPath == nameof(ConstraintModel.Name));
        Assert.Contains(combined, x => x.PropertyPath == nameof(ConstraintModel.Age));
    }

    [Fact]
    public void Conditional_components_are_skipped_without_evaluating_conditions_or_custom_rules()
    {
        var validator = new ConditionalValidator();
        var constraints = Read(validator, out var diagnostics);

        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Name) && x.MinLength == 2);
        Assert.DoesNotContain(constraints, x => x.PropertyPath == nameof(ConstraintModel.Name) && x.Maximum == 10);
        Assert.Contains(diagnostics, x => x.Code == "CONDITIONAL_RULE" && x.Member == nameof(ConstraintModel.Name));
        Assert.Equal(0, validator.ConditionCalls);
        Assert.Equal(0, validator.CustomValidatorCalls);
    }

    [Fact]
    public void Dependent_rules_are_reported_without_invoking_or_projecting_them()
    {
        var constraints = Read(new DependentRuleValidator(), out var diagnostics);

        Assert.Contains(constraints, x => x.PropertyPath == nameof(ConstraintModel.Name));
        Assert.DoesNotContain(constraints, x => x.PropertyPath == nameof(ConstraintModel.Age));
        Assert.Contains(diagnostics, x => x.Code == "DEPENDENT_RULE" && x.Member == nameof(ConstraintModel.Name));
    }

    [Fact]
    public void Rejects_override_names_and_child_mappings_with_diagnostics()
    {
        var validator = new MappingValidator();
        var constraints = Read(validator, out var diagnostics);

        Assert.DoesNotContain(constraints, x => x.PropertyPath == "wireName");
        Assert.Contains(diagnostics, x => x.Code == "UNMAPPED_MEMBER" && x.Member == "wireName");
        Assert.Contains(diagnostics, x => x.Code == "CHILD_MAPPING_REQUIRED" && x.Member == nameof(MappingModel.Child));
        Assert.True(RuleReader.CanTraverse(validator, nameof(MappingModel.Child), Array.Empty<string>(), true));
        Assert.False(RuleReader.CanTraverse(validator, nameof(MappingModel.Name), Array.Empty<string>(), true));
        Assert.False(RuleReader.CanTraverse(new PlainChildRuleValidator(), nameof(MappingModel.Child), Array.Empty<string>(), true));
    }

    [Fact]
    public void Collection_filters_and_conditional_child_paths_are_not_traversed_or_invoked()
    {
        var validator = new FilteredCollectionValidator();
        var constraints = Read(validator, out var diagnostics);

        Assert.DoesNotContain(constraints, x => x.IsCollectionElement);
        Assert.Contains(diagnostics, x => x.Code == "COLLECTION_FILTER" && x.Member == nameof(ConstraintModel.Tags));
        Assert.Equal(0, validator.FilterCalls);
        Assert.False(RuleReader.CanTraverse(validator, nameof(ConstraintModel.Tags), Array.Empty<string>(), true));

        var conditional = new ConditionalChildValidator();
        Assert.False(RuleReader.CanTraverse(conditional, nameof(MappingModel.Child), Array.Empty<string>(), true));

        var asyncValidator = new AsyncFilteredCollectionValidator();
        var asyncConstraints = Read(asyncValidator, out var asyncDiagnostics);
        Assert.DoesNotContain(asyncConstraints, x => x.IsCollectionElement);
        Assert.Contains(asyncDiagnostics, x => x.Code == "COLLECTION_FILTER" && x.Member == nameof(ConstraintModel.Tags));
        Assert.Equal(0, asyncValidator.FilterCalls);
        Assert.False(RuleReader.CanTraverse(asyncValidator, nameof(ConstraintModel.Tags), Array.Empty<string>(), true));
    }

    [Fact]
    public void Explicit_include_can_be_traversed_only_when_it_is_unambiguous_and_unconditional()
    {
        var validator = new IncludingValidator();

        Assert.True(RuleReader.CanTraverse(validator, string.Empty, Array.Empty<string>(), true));

        var conditional = new ConditionalIncludingValidator();
        Assert.False(RuleReader.CanTraverse(conditional, string.Empty, Array.Empty<string>(), true));

        var duplicateUnconditional = new MultipleIncludingValidator();
        Assert.True(RuleReader.CanTraverse(duplicateUnconditional, string.Empty, Array.Empty<string>(), true));
    }

    private static IReadOnlyList<RuleConstraint> Read<T>(IValidator<T> validator, out List<Diagnostic> diagnostics,
        IReadOnlyCollection<string> ruleSets = null, bool includeDefaultRules = true)
    {
        var collected = new List<Diagnostic>();
        diagnostics = collected;
        return RuleReader.Read(validator, ruleSets ?? Array.Empty<string>(), includeDefaultRules, false,
            (code, member) => collected.Add(new Diagnostic(code, member)));
    }

    private sealed record Diagnostic(string Code, string Member);

    public sealed class ConstraintModel
    {
        public string Name { get; set; }
        public int Age { get; set; }
        public int Quantity { get; set; }
        public decimal Score { get; set; }
        public List<string> Tags { get; set; } = new();
        public NestedModel Details { get; set; } = new();
    }

    public sealed class NestedModel { public string Code { get; set; } }

    private sealed class ConstraintValidator : AbstractValidator<ConstraintModel>
    {
        public ConstraintValidator()
        {
            RuleFor(x => x.Name).NotNull().NotEmpty().Length(2, 12);
            RuleFor(x => x.Age).GreaterThan(3).LessThanOrEqualTo(100);
            RuleFor(x => x.Quantity).InclusiveBetween(1, 20);
            RuleFor(x => x.Score).ExclusiveBetween(0.1m, 9.9m);
            RuleFor(x => x.Tags).NotEmpty();
            RuleForEach(x => x.Tags).NotEmpty();
            RuleFor(x => x.Details.Code).NotEmpty();
        }
    }

    private sealed class NumericNotEmptyValidator : AbstractValidator<ConstraintModel>
    {
        public NumericNotEmptyValidator() => RuleFor(x => x.Age).NotEmpty();
    }

    private sealed class NonNullableNotNullValidator : AbstractValidator<ConstraintModel>
    {
        public NonNullableNotNullValidator() => RuleFor(x => x.Age).NotNull();
    }

    public sealed class FormatModel
    {
        public string Email { get; set; }
        public string Code { get; set; }
        public string UnicodeCode { get; set; }
        public string PlatformSpecificCode { get; set; }
    }

    private sealed class FormatValidator : AbstractValidator<FormatModel>
    {
        public FormatValidator()
        {
            RuleFor(x => x.Email).EmailAddress();
            RuleFor(x => x.Code).Matches("^[A-Z0-9_-]+$");
            RuleFor(x => x.UnicodeCode).Matches("^[\\u4e00-\\u9fa5]+$");
            RuleFor(x => x.PlatformSpecificCode).Matches("\\A[A-Z]+\\z");
        }
    }

    private sealed class RuleSetValidator : AbstractValidator<ConstraintModel>
    {
        public RuleSetValidator()
        {
            RuleFor(x => x.Name).NotEmpty();
            RuleSet("Create", () => RuleFor(x => x.Age).GreaterThanOrEqualTo(18));
        }
    }

    private sealed class ConditionalValidator : AbstractValidator<ConstraintModel>
    {
        public int ConditionCalls { get; private set; }
        public int CustomValidatorCalls { get; private set; }

        public ConditionalValidator()
        {
            RuleFor(x => x.Name).MinimumLength(2).MaximumLength(10)
                .When(_ => { ConditionCalls++; return true; }, ApplyConditionTo.CurrentValidator);
            RuleFor(x => x.Age).Must(_ => { CustomValidatorCalls++; return true; });
        }
    }

    private sealed class DependentRuleValidator : AbstractValidator<ConstraintModel>
    {
        public DependentRuleValidator()
        {
            RuleFor(x => x.Name).NotEmpty().DependentRules(() =>
                RuleFor(x => x.Age).GreaterThan(3));
        }
    }

    public sealed class MappingModel
    {
        public string Name { get; set; }
        public ChildModel Child { get; set; }
    }

    public sealed class ChildModel { public string Value { get; set; } }

    private sealed class ChildValidator : AbstractValidator<ChildModel>
    {
        public ChildValidator() => RuleFor(x => x.Value).NotEmpty();
    }

    private sealed class MappingValidator : AbstractValidator<MappingModel>
    {
        public MappingValidator()
        {
            RuleFor(x => x.Name).NotEmpty().OverridePropertyName("wireName");
            RuleFor(x => x.Child).SetValidator(new ChildValidator());
        }
    }

    private sealed class FilteredCollectionValidator : AbstractValidator<ConstraintModel>
    {
        public int FilterCalls { get; private set; }

        public FilteredCollectionValidator()
        {
            RuleForEach(x => x.Tags).Where(_ => { FilterCalls++; return true; }).NotEmpty();
        }
    }

    private sealed class ConditionalChildValidator : AbstractValidator<MappingModel>
    {
        public ConditionalChildValidator()
        {
            RuleFor(x => x.Child).SetValidator(new ChildValidator()).When(_ => true);
        }
    }

    private sealed class PlainChildRuleValidator : AbstractValidator<MappingModel>
    {
        public PlainChildRuleValidator() => RuleFor(x => x.Child).NotNull();
    }

    private sealed class AsyncFilteredCollectionValidator : AbstractValidator<ConstraintModel>
    {
        public int FilterCalls { get; private set; }

        public AsyncFilteredCollectionValidator()
        {
            RuleForEach(x => x.Tags).WhereAsync(_ => { FilterCalls++; return Task.FromResult(true); }).NotEmpty();
        }
    }

    private sealed class IncludedValidator : AbstractValidator<MappingModel>
    {
        public IncludedValidator() => RuleFor(x => x.Name).NotEmpty();
    }

    private sealed class IncludingValidator : AbstractValidator<MappingModel>
    {
        public IncludingValidator() => Include(new IncludedValidator());
    }

    private sealed class SecondIncludedValidator : AbstractValidator<MappingModel>
    {
        public SecondIncludedValidator() => RuleFor(x => x.Child).NotNull();
    }

    private sealed class MultipleIncludingValidator : AbstractValidator<MappingModel>
    {
        public MultipleIncludingValidator()
        {
            Include(new IncludedValidator());
            Include(new SecondIncludedValidator());
        }
    }

    private sealed class ConditionalIncludingValidator : AbstractValidator<MappingModel>
    {
        public ConditionalIncludingValidator()
        {
            When(_ => true, () => Include(new IncludedValidator()));
        }
    }
}
