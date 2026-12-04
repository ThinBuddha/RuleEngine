using System;
using Xunit;
using Rules;
using Rules.Parser;
using Rules.Rules;

namespace RuleParserTest
{
    public class TestRuleParser
    {
        [Fact]
        public void TestOneRuleOneLine()
        {
           /* All in one line:
            * Rule myrule 
            * if length + 5 * width - 12 / (Factor - 3.55) > smallNumber 
            * then smallNumber := length + 5 * width - 12 / (Factor - 3.55E13)
            */
            string input = "Rule myrule if length+5 * width - 12 / (Factor - 3.55) > smallNumber then smallNumber := length+5 * width - 12 / (Factor - 3.55E13)";
            RuleParser parser = new RuleParser(RulePart.Rule);
            parser.Parse(input);
            Assert.True(parser.SyntaxErrors.Count == 0, "");
            Assert.True(parser.ParseTree == "Rule(Id(myrule)If()Cond(CompExpr(Expr(Term(Factor(Id(length)))MathOp(+)Term(Factor(Integer(5))MathOp(*)Factor(Id(width)))MathOp(-)Term(Factor(Integer(12))MathOp(/)Factor(Lhook()Expr(Term(Factor(Id(Factor)))MathOp(-)Term(Factor(Float(3.55))))Rhook())))Compare(>)Expr(Term(Factor(Id(smallNumber))))))Then()Concl(AssignExpr(Id(smallNumber)Assign(:=)Expr(Term(Factor(Id(length)))MathOp(+)Term(Factor(Integer(5))MathOp(*)Factor(Id(width)))MathOp(-)Term(Factor(Integer(12))MathOp(/)Factor(Lhook()Expr(Term(Factor(Id(Factor)))MathOp(-)Term(Factor(Float(3.55E13))))Rhook()))))))", "");
       }

        [Fact]
        public void TestOneRuleMultipleLines()
        {
            /* With carriage return/linefeed:
             * Rule myrule 
             * if length + 5 * width - 12 / (Factor - 3.55) > smallNumber 
             * then smallNumber := length + 5 * width - 12 / (Factor - 3.55E13)
             */
            string input = 
                "Rule myrule " + Environment.NewLine +
                "priority 12" + Environment.NewLine +
                "if length+5 * width - 12 / (Factor - 3.55) > smallNumber " + Environment.NewLine +
                "then smallNumber := length+5 * width - 12 / (Factor - 3.55E13)";

            RuleParser parser = new RuleParser(RulePart.Rule);
            parser.Parse(input);
            Assert.True(parser.SyntaxErrors.Count == 0, "");
            Assert.True(parser.ParseTree == "Rule(Id(myrule)Prio(Integer(12))If()Cond(CompExpr(Expr(Term(Factor(Id(length)))MathOp(+)Term(Factor(Integer(5))MathOp(*)Factor(Id(width)))MathOp(-)Term(Factor(Integer(12))MathOp(/)Factor(Lhook()Expr(Term(Factor(Id(Factor)))MathOp(-)Term(Factor(Float(3.55))))Rhook())))Compare(>)Expr(Term(Factor(Id(smallNumber))))))Then()Concl(AssignExpr(Id(smallNumber)Assign(:=)Expr(Term(Factor(Id(length)))MathOp(+)Term(Factor(Integer(5))MathOp(*)Factor(Id(width)))MathOp(-)Term(Factor(Integer(12))MathOp(/)Factor(Lhook()Expr(Term(Factor(Id(Factor)))MathOp(-)Term(Factor(Float(3.55E13))))Rhook()))))))", "");
        }

        [Theory]
        [InlineData("Priority 12 Weight 75", 12, 0.75)]
        [InlineData("Priority 12 cErTaInTy 87.5", 12, 0.875)]
        [InlineData("Weight 0.5", 1, 0.005)]
        [InlineData("Certainty 100", 1, 1.0)]
        [InlineData("", 1, 1.0)]
        public void ParsesOptionalRuleWeight(string header, int priority, double weight)
        {
            var parser = new RuleParser(RulePart.RuleContainer);
            parser.Parse($"RuleContainer C Rule R {header} If Weight > 10 Then Certainty");

            Assert.Empty(parser.SyntaxErrors);
            var container = Assert.Single(((RulesBuilder)parser.Builder).RuleContainers.Containers);
            var rule = Assert.Single(container.Rules);
            Assert.Equal(priority, rule.Priority);
            Assert.Equal(weight, rule.Weight.Value);
            Assert.Equal("Weight > 10", Assert.Single(rule.Conditions).ToString());
            Assert.Equal("Certainty", Assert.Single(rule.Conclusions).LeftExpr);

            var ruleParser = new RuleParser();
            ruleParser.Parse(rule.ToString());

            Assert.Empty(ruleParser.SyntaxErrors);
            Assert.Equal(weight, Assert.IsType<Rule>(ruleParser.Builder.Result).Weight.Value);
        }

        [Theory]
        [InlineData("Weight")]
        [InlineData("Certainty high")]
        [InlineData("Weight -1")]
        [InlineData("Weight 0")]
        [InlineData("Certainty 100.1")]
        [InlineData("Weight 1.0e500")]
        [InlineData("Weight 25 Certainty 75")]
        [InlineData("Weight 25 Priority 12")]
        public void RejectsInvalidRuleWeight(string header)
        {
            var parser = new RuleParser();
            parser.Parse($"Rule R {header} If Ready Then Done");

            Assert.NotEmpty(parser.SyntaxErrors);
        }

        [Fact]
        public void TestIfIfSyntaxError()
        {
            string input = "rule myrule description if";
            RuleParser parser = new RuleParser(RulePart.Rule);
            parser.Parse(input);

            Assert.True(parser.SyntaxErrors.Count == 5 &&
              parser.SyntaxErrors[0].Item1 ==
                 "Syntax error at Row 0 Column 24: expected String but instead encountered \"if\"") ;
        }

        [Fact]
        public void TestOneComplexRule()
        {
            string input =
                "RULE myComplexRule " + Environment.NewLine +
                "IF length+5 * width - 12 / (Factor - 3.55) > smallNumber " + Environment.NewLine +
                "AND IsTrueOrMaybeNot" + Environment.NewLine +
                "THEN smallNumber := length+5 * width - 12 / (Factor - 3.55E13)" + Environment.NewLine +
                "AND IsNotTrueAfterAll";

            RuleParser parser = new RuleParser(RulePart.Rule);
            parser.Parse(input);
            Assert.True(parser.SyntaxErrors.Count == 0, "");
            Assert.True(parser.ParseTree == "Rule(Id(myComplexRule)If()Cond(CompExpr(Expr(Term(Factor(Id(length)))MathOp(+)Term(Factor(Integer(5))MathOp(*)Factor(Id(width)))MathOp(-)Term(Factor(Integer(12))MathOp(/)Factor(Lhook()Expr(Term(Factor(Id(Factor)))MathOp(-)Term(Factor(Float(3.55))))Rhook())))Compare(>)Expr(Term(Factor(Id(smallNumber)))))LogicalOp(AND)CompExpr(Expr(Term(Factor(Id(IsTrueOrMaybeNot))))))Then()Concl(AssignExpr(Id(smallNumber)Assign(:=)Expr(Term(Factor(Id(length)))MathOp(+)Term(Factor(Integer(5))MathOp(*)Factor(Id(width)))MathOp(-)Term(Factor(Integer(12))MathOp(/)Factor(Lhook()Expr(Term(Factor(Id(Factor)))MathOp(-)Term(Factor(Float(3.55E13))))Rhook()))))LogicalOp(AND)AssignExpr(Id(IsNotTrueAfterAll))))", "");
        }

        [Fact]
        public void TestMultipleRules()
        {
            string input =
                "RULE myComplexRule " + Environment.NewLine +
                "IF length+5 * width - 12 / (Factor - 3.55) > smallNumber " + Environment.NewLine +
                "AND IsTrueOrMaybeNot" + Environment.NewLine +
                "THEN smallNumber := length+5 * width - 12 / (Factor - 3.55E13)" + Environment.NewLine +
                "AND IsNotTrueAfterAll" + Environment.NewLine
                + Environment.NewLine +
                "RULE my2ndRule " + Environment.NewLine +
                "IF length+5 - 3.55 > smallNumber " + Environment.NewLine +
                "AND IsTrueOrMaybeNot" + Environment.NewLine +
                "THEN IsNotTrueAfterAll" + Environment.NewLine + Environment.NewLine;

            RuleParser parser = new RuleParser(RulePart.Rule);
            parser.Parse(input);
            Assert.True(parser.SyntaxErrors.Count == 0, "");
            Assert.True(parser.ParseTree == "Rule(Id(myComplexRule)If()Cond(CompExpr(Expr(Term(Factor(Id(length)))MathOp(+)Term(Factor(Integer(5))MathOp(*)Factor(Id(width)))MathOp(-)Term(Factor(Integer(12))MathOp(/)Factor(Lhook()Expr(Term(Factor(Id(Factor)))MathOp(-)Term(Factor(Float(3.55))))Rhook())))Compare(>)Expr(Term(Factor(Id(smallNumber)))))LogicalOp(AND)CompExpr(Expr(Term(Factor(Id(IsTrueOrMaybeNot))))))Then()Concl(AssignExpr(Id(smallNumber)Assign(:=)Expr(Term(Factor(Id(length)))MathOp(+)Term(Factor(Integer(5))MathOp(*)Factor(Id(width)))MathOp(-)Term(Factor(Integer(12))MathOp(/)Factor(Lhook()Expr(Term(Factor(Id(Factor)))MathOp(-)Term(Factor(Float(3.55E13))))Rhook()))))LogicalOp(AND)AssignExpr(Id(IsNotTrueAfterAll))))Rule(Id(my2ndRule)If()Cond(CompExpr(Expr(Term(Factor(Id(length)))MathOp(+)Term(Factor(Integer(5)))MathOp(-)Term(Factor(Float(3.55))))Compare(>)Expr(Term(Factor(Id(smallNumber)))))LogicalOp(AND)CompExpr(Expr(Term(Factor(Id(IsTrueOrMaybeNot))))))Then()Concl(AssignExpr(Id(IsNotTrueAfterAll))))", "");
        }

        [Fact]
        public void TestRuleWithFullyQuantifiedName()
        {
            string input = "Rule Model.Persons.Occupations.Check If age >= 18 And status = legal Then isEmployable";
            RuleParser parser = new RuleParser(RulePart.Rule);
            parser.Parse(input);
            Assert.True(parser.SyntaxErrors.Count == 0, "");
            Assert.True(parser.ParseTree == "Rule(Id(Model.Persons.Occupations.Check)If()Cond(CompExpr(Expr(Term(Factor(Id(age))))Compare(>=)Expr(Term(Factor(Integer(18)))))LogicalOp(And)CompExpr(Expr(Term(Factor(Id(status))))Compare(=)Expr(Term(Factor(Id(legal))))))Then()Concl(AssignExpr(Id(isEmployable))))", "");
        }

        [Fact]
        public void TestRuleWithFullyQuantifiedIds()
        {
            string input = "Rule Model.Persons.Occupations.Check If person.age >= 18 And person.legal.status = legal Then isEmployable";
            RuleParser parser = new RuleParser(RulePart.Rule);
            parser.Parse(input);
            Assert.True(parser.SyntaxErrors.Count == 0, "");
            Assert.True(parser.ParseTree == "Rule(Id(Model.Persons.Occupations.Check)If()Cond(CompExpr(Expr(Term(Factor(Id(person.age))))Compare(>=)Expr(Term(Factor(Integer(18)))))LogicalOp(And)CompExpr(Expr(Term(Factor(Id(person.legal.status))))Compare(=)Expr(Term(Factor(Id(legal))))))Then()Concl(AssignExpr(Id(isEmployable))))", "");
        }
    }
}
