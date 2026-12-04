using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Rules.Expression;
using Rules.Model;
using Percentage = Probabilities.Probability;

namespace Rules.Rules
{
    /// <summary>
    /// A list of conditions and optionally a list of conclusions.
    /// </summary>
    public class Rule : IComparable<Rule>
    {
        public string Name { get; private set; }
        public int Priority { get; set; } = 1;
        private Percentage _weight = Percentage.Max;
        public Percentage Weight
        {
            get => _weight;
            set
            {
                if (value?.Value is not (> 0 and <= 1))
                    throw new ArgumentOutOfRangeException(nameof(value), "Rule certainty must be greater than 0 and at most 1.");
                _weight = value;
            }
        }
        public List<TCompareExpression> Conditions { get; } = [];
        public List<TAssignExpression> Conclusions { get; } = [];

        int IComparable<Rule>.CompareTo(Rule other)
        {
            if (other == null)
            {
                return 1;
            }
            if (Priority < other.Priority)
            {
                return -1;
            }
            if (Priority > other.Priority)
            {
                return 1;
            }
            return 0;
        }

        public bool Evaluate(ValueBag context) => Evaluate(context, out _);

        internal bool Evaluate(ValueBag context, out IReadOnlyList<ConclusionEvidence> conclusions)
        {
            var matched = TryMatch(context, out var certainty);
            conclusions = matched ? AssertConclusions(context, certainty) : [];
            return matched;
        }

        internal bool TryMatch(ValueBag context, out double certainty)
        {
            certainty = 1;
            var matched = true;
            foreach (TCompareExpression condition in Conditions)
            {
                using var proof = context.ProofRecorder?.Begin(ProofNodeKind.Condition, condition.ToString());
                if (!matched)
                {
                    proof?.State(ProofState.Skipped);
                    continue;
                }

                using var evidence = context.TrackEvidence();
                matched = condition.Evaluate(context);
                certainty = Math.Min(certainty, evidence.Certainty);
                proof?.Complete(matched, evidence.Certainty);
                if (!matched && proof == null) break;
            }
            return matched;
        }

        public void AssertConclusions(ValueBag context) => AssertConclusions(context, 1);

        internal IReadOnlyList<ConclusionEvidence> AssertConclusions(ValueBag context, double certainty)
        {
            var evidence = new List<ConclusionEvidence>(Conclusions.Count);
            foreach (TAssignExpression conclusion in Conclusions)
            {
                evidence.Add(conclusion.Evaluate(context, certainty, Weight.Value));
            }
            return evidence;
        }

        public void AddCondition(TCompareExpression compareExpr)
        {
            Conditions.Add(compareExpr);
        }

        // The only allowed operator in a conclusion is ":=" ("assign")
        // some concepts might/need to be added, like "range":
        // e.g. ... then Employee1.Salary.Range := [60K, 100K] ("lies between this and that")
        public void AddConclusion(TAssignExpression assignExpr)
        {
            Conclusions.Add(assignExpr);
        }

        public void SetName(string value)
        {
            Name = value;
        }

        public override string ToString()
        {
            StringBuilder result = new();

            result.Append($"Rule\t\t{Name}");
            result.Append(Environment.NewLine);
            result.Append($"Priority\t{Priority}");
            result.Append(Environment.NewLine);
            result.Append(CultureInfo.InvariantCulture, $"Weight\t\t{Weight.Value * 100}");
            result.Append(Environment.NewLine);

            result.Append("If\t\t");
            for (int i = 0; i < Conditions.Count; i++)
            {
                TCompareExpression expr = Conditions[i];
                result.Append(expr.ToString());

                if (i < Conditions.Count - 1)
                {
                    result.Append(Environment.NewLine);
                    result.Append("And\t\t");
                }
            }
            result.Append(Environment.NewLine);
            result.Append("Then\t\t");
            for (int i = 0; i < Conclusions.Count; i++)
            {
                TAssignExpression expr = Conclusions[i];
                result.Append(expr.ToString());

                if (i < Conclusions.Count - 1)
                {
                    result.Append(Environment.NewLine);
                    result.Append("And\t\t\t");
                }
            }

            return result.ToString();
        }

        public override bool Equals(object rule)
        {
            return rule is Rule other && StringComparer.Ordinal.Equals(Name, other.Name);
        }

        public override int GetHashCode()
        {
            return Name == null ? 0 : StringComparer.Ordinal.GetHashCode(Name);
        }
    }

    /// <summary>
    /// Depending on the type of rule(s) and evaluation method, can be a list of rules or a rule-tree
    /// </summary>
    public sealed record ConclusionEvidence(string Name, object Value, double Certainty);

    public class RuleTrace
    {
        public readonly Rule Rule;
        public readonly string ContainerName;
        private readonly List<ConclusionEvidence> _evidence = [];
        public IReadOnlyList<ConclusionEvidence> Evidence => _evidence;

        internal void Record(IEnumerable<ConclusionEvidence> evidence) => _evidence.AddRange(evidence);

        public RuleTrace(Rule rule, string containerName = null)
        {
            Rule = rule;
            ContainerName = containerName;
        }

        public override string ToString()
        {
            StringBuilder builder = new();

            builder.Append($"\tRule \"{Rule.Name}\"{(ContainerName == null ? "" : $" in container \"{ContainerName}\"")} says:");
            builder.Append(Environment.NewLine);
            foreach (TAssignExpression conclusion in Rule.Conclusions)
            {
                builder.Append($"\t\t{conclusion}");
                builder.Append(Environment.NewLine);
            }

            builder.Append("\tBecause:");
            builder.Append(Environment.NewLine);
            foreach (TCompareExpression condition in Rule.Conditions)
            {
                builder.Append($"\t\t{condition}");
                builder.Append(Environment.NewLine);
            }
            return builder.ToString();
        }
    }

    public class RuleEvaluateResult
    {
        public DeductionProof Proof { get; internal set; }
        public readonly List<RuleTrace> RuleTrace = [];
        /// <summary>
        /// If <see cref="RuleGotFired"/> it true then at least one rule in the <see cref="RuleContainer"/> got fired.
        /// </summary>
        public bool RuleGotFired { get { return RuleTrace.Count > 0; } }

        /// <summary>
        /// In case of deduction, if a query result could not be determined the property ProvenByInduction will be null. Otherwise true (proven to be true) or false (proven to be false)
        /// In case of other types of inteference the property will by definition be null (not applicable)
        /// </summary>
        public bool? ProvenByInduction { get; internal set; }

        public override string ToString()
        {
            StringBuilder builder = new();
            foreach (RuleTrace ruleTrace in RuleTrace)
            {
                builder.Append($"{ruleTrace}");
                builder.Append(Environment.NewLine);
            }
            return builder.ToString();
        }

        public RuleTrace AddOrGetRule(Rule rule, string containerName = null)
        {
            RuleTrace ruleTrace = RuleTrace.Find(t => ReferenceEquals(t.Rule, rule));
            if (ruleTrace == null)
            {
                ruleTrace = new RuleTrace(rule, containerName);
                RuleTrace.Add(ruleTrace);
            }
            return ruleTrace;
        }

        public void DeleteRule(Rule rule)
        {
            for (int i = RuleTrace.Count - 1; i >= 0; i--)
            {
                if (RuleTrace[i].Rule == rule)
                {
                    RuleTrace.RemoveAt(i);
                    break;
                }
            }
        }
    }

}
