# Rule language reference

## Example

```text
RuleContainer Determine.shipping

Rule domestic.standard
Priority 10
Weight 85
If Order.Country = "Netherlands" and
   Order.Weight <= 20 and
   not Order.Is.Express
Then Shipping.Method := "standard" and
     Shipping.Is.Available
```

Keywords are case-insensitive. Whitespace and line breaks generally separate tokens but do not otherwise define structure.

## Containers and rules

A rule file may begin with one model directive, followed by one or more containers:

```text
[enforce model "<types-file-name>"]

RuleContainer <container-name>

Rule <rule-name>
[Priority <integer>]
[Weight <percentage> | Certainty <percentage>]
If <condition> [and <condition> ...]
Then <conclusion> [and <conclusion> ...]
```

The optional `enforce model` directive must appear before the first container. `RuleParser.ModelFileName` exposes the quoted filename, and the parse tree includes a `ModelFile(...)` entry. When present, the API requires matching `modelFileName` and `modelSource` fields. It parses the model and validates all rule IDs and expressions against its classes, types, and units before evaluation.

Container and rule names are identifiers. Dots can be used to qualify names, for example `Pricing.Insurance` or `Customer.Is.Adult`.

`Priority` is optional and defaults to `1`. Lower numeric priorities run first in fire-once mode.

`Weight` and `Certainty` are interchangeable. Specify either keyword once, after `Priority` if present and before `If`. Write a number greater than `0` and at most `100`, such as `87.5`. The default is `100`. The parser divides the number by 100 to get the rule's certainty.

When a rule fires, each conclusion gets the rule certainty multiplied by the lowest certainty of the facts used in its conditions and in that conclusion's assignment expression. Literals, supplied facts, and user answers default to certainty `1`. For example, an `80` rule using a `0.9` fact produces a conclusion with certainty `0.72`. A `75` rule that uses that conclusion as its sole evidence produces `0.54`.

The engine retains the evidence for each assertion and keeps the highest certainty when rules assert the same fact value. Forward chaining scores each conclusion when its rule fires. Deduction keeps the first established value and checks subsequent rules for corroboration using facts already available at that point.

## Identifiers and literals

### Identifiers

Identifiers match this general shape:

```text
Customer
Customer.Age
order_line1.product_code
```

They start with a letter or underscore. Later characters may include letters, digits, underscores, and dot-separated segments.

Although keywords are case-insensitive, fact names are stored in a case-sensitive dictionary. Use consistent casing for identifiers throughout a rule set and its queries.

### Numeric literals

```text
42
-17
3.1415
1.5e+3
```

Integers and floating-point values are supported. Arithmetic between an integer and a floating-point value promotes the integer to floating point.

### Unit suffixes with an enforced model

When a rule file starts with `enforce model "model.txt"`, numeric literals used for a unit-bearing property must include an exact, case-sensitive unit symbol, separated from the number by whitespace. Standard units are predefined in every model: declare `type Weight of Kilograms` and write `Parcel.Weight > 5 kg` and `Parcel.Weight := 2500 g`. Related predefined units are converted automatically. Other examples are `1.5 min`, `25 %`, `20 °C`, and `80 km/h`. User declarations cannot redefine standard unit names or symbols. Bare `5`, a full unit name, an unknown short name, and an unrelated unit are rejected. Zero also requires its suffix.

Identifiers already obtain their units from the model: `Parcel.Weight := Other.Weight` needs no suffix. Comparisons and addition/subtraction convert compatible units to the left operand's unit (`Parcel.Weight + 500 g`); assignments store the result in the property's declared unit. Multiplication and division by a unitless scalar remain valid (`Parcel.Weight * 2`). Numeric properties without a unit use bare literals. Model declaration bounds and numeric answers supplied through the GUI/API remain plain numbers in the property's declared unit. Rules using multiple predefined units for the same quantity produce a warning without blocking loading. See [Types and units](../RuleParser/doc/Further%20design/Types%20and%20units.md) for conversion details and limits.

Without an `enforce model` directive, unit suffixes are invalid; continue writing plain numeric literals. The referenced model must still be supplied when importing enforced rules.

### String literals

```text
"Netherlands"
"standard delivery"
```

Strings are enclosed in double quotes. The tokenizer does not currently define an escape syntax for embedded quotes.

### Boolean values

There are no `true` or `false` literal keywords in rule syntax. A Boolean fact is expressed as a bare identifier, optionally prefixed with `not`:

```text
Customer.Is.Active
not Customer.Is.Blocked
```

## Conditions

A rule condition can be a Boolean identifier or a comparison:

```text
If Customer.Is.Active
If not Customer.Is.Blocked
If Customer.Age >= 18
If Customer.Country = "Netherlands"
```

Multiple conditions are joined with `and`:

```text
If Customer.Is.Active and
   Customer.Age >= 18 and
   not Customer.Is.Blocked
```

Every condition must be true for the rule to fire. `or` is not supported.

### Comparison operators

| Operator | Meaning |
| --- | --- |
| `=` | Equal |
| `<>` | Not equal |
| `>` | Greater than |
| `<` | Less than |
| `>=` | Greater than or equal |
| `<=` | Less than or equal |

## Conclusions

A bare identifier asserts a Boolean fact with value `true`:

```text
Then Application.Is.Approved
```

The `:=` operator assigns the value of an expression:

```text
Then Discount.Percentage := 10
Then Order.Total := Order.Subtotal + Order.Tax
Then Shipping.Method := "express"
```

Multiple conclusions can be joined with `and`:

```text
Then Application.Is.Approved and
     Application.RiskClass := "low"
```

`=` compares values in conditions; `:=` assigns values in conclusions.

## Expressions

Expressions support:

- addition and subtraction with `+` and `-`;
- multiplication and division with `*` and `/`;
- parentheses;
- unary minus;
- identifiers and numeric or string literals.

Multiplication and division bind more tightly than addition and subtraction:

```text
Order.Total := Order.Base + Order.Quantity * Order.UnitPrice
```

Parentheses can override precedence:

```text
Order.Total := (Order.Base + Order.Quantity) * Order.UnitPrice
```

Integer division produces an integer result. Include a floating-point operand when a fractional result is required:

```text
Ratio.Integer := 3 / 2
Ratio.Decimal := 3 / 2.0
```

String `+` concatenates strings. String subtraction returns the part before the first occurrence of the right-hand string, or the original value if there is no match. Multiplication and division are not supported for strings.

## Comments

Line comments begin with `//`:

```text
// Domestic orders are evaluated first.
Rule domestic
If Order.Is.Domestic
Then Shipping.Zone := 1
```

Block comments use `/* ... */`:

```text
/*
  Experimental rules retained for later work.
*/
```

## Complete deduction example

```text
RuleContainer Determine.how.to.travel

Rule gas.price.netherlands
If Travel.Country = "Netherlands"
Then Price.Of.Gas := "high"

Rule choose.train
If Distance.To.Travel = "long" and
   Price.Of.Gas = "high"
Then Travel.By.Train
```

With deduction selected, the query is:

```text
Travel.By.Train
```

The engine looks for a rule concluding `Travel.By.Train`. To evaluate that rule, it needs `Distance.To.Travel` and `Price.Of.Gas`. It can derive `Price.Of.Gas` from the first rule and asks the host application for values that no rule can derive.

## Features present in the object model but not in active syntax

The runtime model contains concepts that rule files cannot currently configure reliably:

- container evaluation strategies;
- rule descriptions (a parser branch exists, but description tokens are not currently consumed and retained correctly).

Configure evaluation strategies in the embedding application or choose one when loading a file in `CommandShell`.
