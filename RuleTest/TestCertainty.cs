using System.Linq;
using Rules.Expression;
using Rules.Model;
using Rules.QueryInterpreter;
using Rules.Rules;
using Xunit;

namespace RuleTest
{
    public class TestCertainty
    {
        [Theory]
        [InlineData(EvaluationType.FireOnce)]
        [InlineData(EvaluationType.Iteration)]
        [InlineData(EvaluationType.Deduction)]
        public void MultipliesRuleWeightByWeakestEvidence(EvaluationType mode)
        {
            var context = new ValueBag();
            context.AddOrUpdateValue("Fact", new TConstantNumValue(true).WithCertainty(0.9));
            context.MessageSink.GetUserInput = (id, _) =>
            {
                Assert.Equal("Answer", id.Name);
                return new TConstantNumValue(true).WithCertainty(0.95);
            };

            var result = Run("""
                RuleContainer C
                Rule first Priority 1 Weight 80 If Fact and Answer and Fact Then Intermediate
                Rule second Priority 2 Certainty 75 If Intermediate Then Goal
                """, mode, context);

            Assert.Equal(0.72, context.GetValue("Intermediate").Certainty, 12);
            Assert.Equal(0.54, context.GetValue("Goal").Certainty, 12);
            var conclusion = Assert.Single(result.RuleTrace.SelectMany(rule => rule.Evidence), item => item.Name == "Goal");
            Assert.Equal(0.54, conclusion.Certainty, 12);
            if (mode == EvaluationType.Deduction)
                Assert.Equal(0.54, result.Proof.Root.Certainty.Value, 12);
        }

        [Theory]
        [InlineData(EvaluationType.FireOnce)]
        [InlineData(EvaluationType.Iteration)]
        [InlineData(EvaluationType.Deduction)]
        public void KeepsBothProofsAndUsesTheStrongerCertainty(EvaluationType mode)
        {
            var context = new ValueBag();
            context.AddOrUpdateValue("Ready", new TConstantNumValue(true));
            var result = Run("""
                RuleContainer C
                Rule weak Priority 1 Weight 50 If Ready Then Goal
                Rule strong Priority 2 Weight 90 If Ready Then Goal
                Rule weaker Priority 3 Weight 25 If Ready Then Goal
                """, mode, context);

            Assert.Equal(new[] { 0.5, 0.9, 0.25 }, result.RuleTrace.SelectMany(rule => rule.Evidence).Select(item => item.Certainty));
            Assert.Equal(0.9, context.GetValue("Goal").Certainty);
            if (mode == EvaluationType.Deduction)
                Assert.Equal(0.9, result.Proof.Root.Certainty);
        }

        [Fact]
        public void DeductionAlternativesRespectTheEstablishedValueAndAvoidNewPrompts()
        {
            var context = new ValueBag();
            context.AddOrUpdateValue("Ready", new TConstantNumValue(true));
            context.AddOrUpdateValue("Amount", new TConstantNumValue(2).WithCertainty(0.6));
            context.MessageSink.GetUserInput = (_, _) => throw new System.InvalidOperationException("Unexpected prompt");
            var result = Run("""
                RuleContainer C
                Rule first Weight 50 If Ready Then Goal := Amount
                Rule same Weight 80 If Ready Then Goal := 2
                Rule different If Ready Then Goal := 3
                Rule unknown If Unknown Then Goal := 2
                Rule circular If Goal = 2 Then Goal := 2
                """, EvaluationType.Deduction, context, "Goal = 2");

            Assert.True(result.ProvenByInduction);
            Assert.Equal(new[] { 0.3, 0.8 }, result.RuleTrace.SelectMany(rule => rule.Evidence).Select(item => item.Certainty));
            Assert.Equal(0.8, context.GetValue("Goal").Certainty);
        }

        private static RuleEvaluateResult Run(string source, EvaluationType mode, ValueBag context, string query = "Goal")
        {
            var container = Assert.Single(TestHelper.ParseRules(source).Containers);
            TestHelper.QueryToExpression(query, new Interpreter(), out var expression, out var errors);
            Assert.Empty(errors);
            return container.Evaluate(context, mode, mode == EvaluationType.Deduction ? expression : null);
        }
    }
}
