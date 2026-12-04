using System.Text.Json;
using Rules.Expression;
using Rules.Model;
using Rules.Parser;
using Rules.QueryInterpreter;
using Rules.Rules;
using Rules.Tasks;

namespace Rules.WebApi;

public sealed class RuleRuntimeService
{
    public ParseResponse Parse(string source, string? modelSource = null, string? modelFileName = null)
    {
        var containers = ParseContainers(source, out var parser, out var derivedModelTypes, out _, modelSource, modelFileName);

        // Derived type information is only needed when no explicit model is enforced.
        return new ParseResponse(
            Containers: GetContainersSummary(containers),
            ParseTree: parser.ParseTree,
            ModelTypes: derivedModelTypes?.StringValues,
            Model: derivedModelTypes is null ? null : DerivedModelDeriver.Derive(derivedModelTypes),
            Warnings: containers.ValidationWarnings);

        static List<ContainerSummary> GetContainersSummary(RuleContainers containers) =>
            [.. containers.Containers.Select(container =>
                    new ContainerSummary(
                        container.Name,
                        [.. container.Rules.Select(rule => new RuleSummary(rule.Name, rule.Priority)) ] ))
            ];
    }

    public EvaluateResponse Evaluate(EvaluateRequest request, Func<UnknownValueRequest, JsonElement?>? getUserInput = null)
    {
        var containers = ParseContainers(request.Source, out _, out var derivedModelTypes, out var explicitModel, request.ModelSource, request.ModelFileName);
        var context = CreateContext(request.Context, request.ContextCertainties);
        var missingFacts = new HashSet<string>(StringComparer.Ordinal);
        var evaluationType = ParseEvaluationType(request.Mode);
        TCompareExpression? query = null;

        ConfigureUnknownValueResolution(context, missingFacts, getUserInput, derivedModelTypes, explicitModel);
        try
        {
            if (evaluationType == EvaluationType.Deduction)
            {
                if (string.IsNullOrWhiteSpace(request.Query))
                {
                    throw new RuleRuntimeException("A query is required for deduction mode", missingFacts);
                }

                var interpreter = new Interpreter();
                var queryResult = Interpreter.QueryToExpression(request.Query);
                if (queryResult.Item2 is { Count: > 0 })
                {
                    throw new RuleSyntaxException(queryResult.Item2);
                }

                query = queryResult.Item1;
            }

            var task = new TTask { RuleContainers = containers };
            var result = task.Evaluate(context, evaluationType, query);

            if (missingFacts.Count > 0)
            {
                throw new RuleRuntimeException("Evaluation needs additional fact values", missingFacts)
                { Proofs = ToProofs(result) };
            }

            return ToEvaluateResponse(result, context);
        }
        catch (TExprException exception)
        {
            if (exception.Id is not null)
            {
                missingFacts.Add(exception.Id.Name);
            }

            throw new RuleRuntimeException(exception.Message, missingFacts, exception);
        }
        finally
        {
            context.MessageSink.NotifyUnknownValue = null;
            context.MessageSink.GetUserInput = null;
        }
    }

    public CalculateResponse Calculate(CalculateRequest request, Func<UnknownValueRequest, JsonElement?>? getUserInput = null)
    {
        var context = CreateContext(request.Context, request.ContextCertainties);
        var missingFacts = new HashSet<string>(StringComparer.Ordinal);

        DerivedModelTypes? derivedModelTypes = new();
        ExplicitModel? explicitModel = null;
        if (!string.IsNullOrWhiteSpace(request.Source)) ParseContainers(request.Source, out _, out derivedModelTypes, out explicitModel, request.ModelSource, request.ModelFileName);
        ConfigureUnknownValueResolution(context, missingFacts, getUserInput, derivedModelTypes, explicitModel);
        try
        {
            var parser = new RuleParser(RulePart.Expression);
            parser.Parse(request.Expression);
            if (parser.SyntaxErrors.Count > 0 || parser.Builder.Result is not TExpression expression)
            {
                throw new RuleSyntaxException(parser.SyntaxErrors);
            }

            return new CalculateResponse(ToJsonValue(expression.Evaluate(context)), ToContext(context))
            { ContextCertainties = ToContextCertainties(context) };
        }
        catch (TExprException exception)
        {
            if (exception.Id is not null)
            {
                missingFacts.Add(exception.Id.Name);
            }

            throw new RuleRuntimeException(exception.Message, missingFacts, exception);
        }
        finally
        {
            context.MessageSink.NotifyUnknownValue = null;
            context.MessageSink.GetUserInput = null;
        }
    }

    private static RuleContainers ParseContainers(string source, out RuleParser parser, out DerivedModelTypes? derivedModelTypes,
        out ExplicitModel? explicitModel,
        string? modelSource = null, string? modelFileName = null)
    {
        explicitModel = null;
        parser = new RuleParser(RulePart.RuleContainer);
        parser.Parse(source);
        if (parser.SyntaxErrors.Count > 0 || parser.Builder is not RulesBuilder builder || builder.RuleContainers is null)
        {
            throw new RuleSyntaxException(parser.SyntaxErrors);
        }

        // No syntax errors, let's see if we need to validate the rules against a model.
        if (parser.ModelFileName != null)
        {
            if (modelSource == null || !string.Equals(parser.ModelFileName, modelFileName, StringComparison.Ordinal))
                throw new RuleSyntaxException(new[] { Tuple.Create($"Model '{parser.ModelFileName}' must be supplied with the rules", string.Empty) });

            // Intention to validate the rules against the model is there, so parse the model and use it to validate the rules.
            var modelParser = new ModelParser();
            modelParser.Parse(modelSource);
            if (modelParser.SyntaxErrors.Count > 0) throw new RuleSyntaxException(modelParser.SyntaxErrors);
            var modelBuilder = (ModelBuilder)modelParser.Builder;
            var modelErrors = modelBuilder.Errors.Concat(modelBuilder.Model.Validate())
                .Concat(new RuleModelValidator(modelBuilder.Model).Validate(builder.RuleContainers)).ToList();
            if (modelErrors.Count > 0)
                throw new RuleSyntaxException(modelErrors.Select(error => Tuple.Create(error, string.Empty)).ToList());
            explicitModel = modelBuilder.Model;
        }

        if (explicitModel is not null)
        {
            derivedModelTypes = null;
            return builder.RuleContainers;
        }

        // Without an explicit model, derive types for input choices and the GUI's derived model.
        try
        {
            derivedModelTypes = DerivedModelTypes.Derive(builder.RuleContainers);
        }
        catch (ArgumentException exception)
        {
            throw new RuleSyntaxException(new[] { Tuple.Create(exception.Message, string.Empty) });
        }

        return builder.RuleContainers;
    }

    private static ValueBag CreateContext(Dictionary<string, JsonElement>? input, Dictionary<string, double>? certainties)
    {
        var context = new ValueBag();
        if (input is null)
        {
            return context;
        }

        foreach (var item in input)
        {
            var value = FromJsonValue(item.Value);
            if (certainties != null && certainties.TryGetValue(item.Key, out var certainty))
                value = ApplyCertainty(item.Key, value, certainty);
            context.AddOrUpdateValue(item.Key, value);
        }

        return context;
    }

    private static void ConfigureUnknownValueResolution(ValueBag context, ISet<string> missingFacts,
        Func<UnknownValueRequest, JsonElement?>? getUserInput, DerivedModelTypes? derivedModelTypes, ExplicitModel? explicitModel)
    {
        TConstantValue? Resolve(TId subject, ValueBag _) 
        {
            if (context.TryGetValue(subject.Name, out var value))
            {
                return value;
            }

            var modelType = explicitModel?.Resolve(subject.Name);
            if (explicitModel != null && modelType == null)
                throw new RuleRuntimeException($"ID '{subject.Name}' does not map to a model property", new[] { subject.Name });
            var inputType = modelType == null ? null : ToInputType(modelType, explicitModel!);
            var choices = inputType?.Values ?? derivedModelTypes?.GetStringValues(subject.Name) ?? [];
            var answer = getUserInput?.Invoke(new UnknownValueRequest(subject.Name, choices,
                ProofSnapshot.From(context.GetDeductionProof()), inputType));
            var certainty = 1.0;
            if (answer is { ValueKind: JsonValueKind.Object } envelope && envelope.TryGetProperty("value", out var payload) &&
                envelope.TryGetProperty("certainty", out var score))
            {
                if (score.ValueKind != JsonValueKind.Number || !score.TryGetDouble(out certainty))
                    throw new RuleRuntimeException($"Certainty for '{subject.Name}' must be a number", new[] { subject.Name });
                answer = payload;
            }
            if (answer is JsonElement input && input.ValueKind != JsonValueKind.Null &&
                !(input.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(input.GetString()) &&
                  !(inputType?.Kind == "string" && inputType.Values.Contains(input.GetString()!, StringComparer.Ordinal))))
            {
                if (inputType != null) ValidateInput(subject.Name, input, inputType);
                return ApplyCertainty(subject.Name, FromJsonValue(input), certainty);
            }

            missingFacts.Add(subject.Name);
            return null;
        }

        context.MessageSink.NotifyUnknownValue = Resolve;
        context.MessageSink.GetUserInput = Resolve;
    }

    private static PromptInputType ToInputType(ModelType type, ExplicitModel model)
    {
        var unit = type.Kind == null ? model.Units[type.BaseName] : null;
        return new PromptInputType(type.Kind ?? unit!.Kind, unit?.ShortName, type.Values.ToArray(), type.Minimum, type.Maximum);
    }

    private static void ValidateInput(string name, JsonElement value, PromptInputType type)
    {
        var valid = type.Kind switch
        {
            "string" => value.ValueKind == JsonValueKind.String &&
                (type.Values.Count == 0 || type.Values.Contains(value.GetString()!, StringComparer.Ordinal)),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "integer" or "real" => value.ValueKind == JsonValueKind.Number &&
                (type.Kind != "integer" || value.GetDouble() == Math.Truncate(value.GetDouble())) &&
                (type.Minimum == null || value.GetDouble() > type.Minimum.Value ||
                    (type.Minimum.Inclusive && value.GetDouble() == type.Minimum.Value)) &&
                (type.Maximum == null || value.GetDouble() < type.Maximum.Value ||
                    (type.Maximum.Inclusive && value.GetDouble() == type.Maximum.Value)),
            _ => false
        };
        if (!valid) throw new RuleRuntimeException($"Value for '{name}' is outside its model type", new[] { name });
    }

    private static EvaluationType ParseEvaluationType(string mode) => mode.Trim().ToLowerInvariant() switch
    {
        "once" or "fireonce" or "fire-once" => EvaluationType.FireOnce,
        "iteration" => EvaluationType.Iteration,
        "deduction" => EvaluationType.Deduction,
        _ => throw new RuleRuntimeException($"Unknown evaluation mode '{mode}'", new HashSet<string>()),
    };

    private static EvaluateResponse ToEvaluateResponse(TTask.TaskEvaluateResults result, ValueBag context) =>
        new(
            result.QueryResult,
            result.TaskTrace.SelectMany(task => task.RuleResult.RuleTrace.Select(trace => new TraceEntry(
                trace.Rule.Name,
                trace.ContainerName ?? task.ContainerName,
                trace.Rule.Conditions.Select(condition => condition.ToString()).ToList(),
                trace.Rule.Conclusions.Select(conclusion => conclusion.ToString()).ToList())
                { Evidence = trace.Evidence })).ToList(),
            result.TaskTrace.Count,
            ToContext(context), ToProofs(result)) { ContextCertainties = ToContextCertainties(context) };

    private static IReadOnlyList<ProofSnapshot> ToProofs(TTask.TaskEvaluateResults result) =>
        result.Evaluations.Where(item => item.RuleResult.Proof is not null)
            .Select(item => ProofSnapshot.From(item.RuleResult.Proof)!).ToArray();

    private static Dictionary<string, object?> ToContext(ValueBag context)
    {
        return context.Values.ToDictionary(item => item.Key, item => (object?)ToJsonValue(item.Value), StringComparer.Ordinal);
    }

    private static Dictionary<string, double> ToContextCertainties(ValueBag context) =>
        context.Values.ToDictionary(item => item.Key, item => item.Value.Certainty, StringComparer.Ordinal);

    private static TConstantValue ApplyCertainty(string name, TConstantValue value, double certainty)
    {
        if (certainty is not (> 0 and <= 1))
            throw new RuleRuntimeException($"Certainty for '{name}' must be greater than 0 and at most 1", new[] { name });
        return certainty == 1 ? value : value.WithCertainty(certainty);
    }

    private static TConstantValue FromJsonValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => new TConstantNumValue(true),
        JsonValueKind.False => new TConstantNumValue(false),
        JsonValueKind.Number when value.TryGetInt32(out var integer) => new TConstantNumValue(integer),
        JsonValueKind.Number => new TConstantNumValue(value.GetDouble()),
        JsonValueKind.String => new TConstantStringValue(value.GetString() ?? string.Empty),
        _ => throw new RuleRuntimeException("Context values must be Boolean, numeric, or string values", new HashSet<string>()),
    };

    private static object ToJsonValue(TConstantValue value) => value switch
    {
        TConstantStringValue text => text.Value,
        TConstantNumValue number when number.Value.ValueType == TConstantNumValue.BoolType => number.Value.BoolValue,
        TConstantNumValue number when number.Value.ValueType == TConstantNumValue.DoubleType => number.Value.DoubleValue,
        TConstantNumValue number => number.Value.IntValue,
        _ => value.ToString() ?? string.Empty,
    };
}

public sealed record PromptInputType(string Kind, string? Unit, IReadOnlyList<string> Values, ModelBound? Minimum, ModelBound? Maximum);
public sealed record UnknownValueRequest(string Name, IReadOnlyList<string> Choices, ProofSnapshot? Why = null, PromptInputType? InputType = null);
public sealed record ParseResponse(
    List<ContainerSummary> Containers,
    string ParseTree,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? ModelTypes,
    DerivedModelClass? Model,
    IReadOnlyList<string> Warnings);
public sealed record ContainerSummary(string Name, List<RuleSummary> Rules);
public sealed record RuleSummary(string Name, int Priority);
public sealed record EvaluateResponse(bool? QueryResult, List<TraceEntry> Trace, int Rounds,
    Dictionary<string, object?> Context, IReadOnlyList<ProofSnapshot> Proofs)
{
    public Dictionary<string, double> ContextCertainties { get; init; } = new();
}
public sealed record TraceEntry(string Rule, string Container, List<string> Conditions, List<string> Conclusions)
{
    public IReadOnlyList<ConclusionEvidence> Evidence { get; init; } = [];
}
public sealed record CalculateResponse(object Value, Dictionary<string, object?> Context)
{
    public Dictionary<string, double> ContextCertainties { get; init; } = new();
}

public sealed class RuleSyntaxException : Exception
{
    public RuleSyntaxException(IReadOnlyList<Tuple<string, string>> syntaxErrors)
        : base(syntaxErrors.Count == 0 ? "The rule source is invalid" : syntaxErrors[0].Item1)
    {
        SyntaxErrors = syntaxErrors.Select(error => error.Item1).ToList();
    }

    public List<string> SyntaxErrors { get; }
}

public sealed class RuleRuntimeException : Exception
{
    public RuleRuntimeException(string message, IEnumerable<string> missingFacts, Exception? inner = null)
        : base(message, inner)
    {
        MissingFacts = missingFacts.Distinct(StringComparer.Ordinal).ToList();
    }

    public List<string> MissingFacts { get; }
    public IReadOnlyList<ProofSnapshot> Proofs { get; init; } = Array.Empty<ProofSnapshot>();
}
