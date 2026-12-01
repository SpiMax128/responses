# Iqb.Responses

Preview of the native .NET implementation of the IQB response coding engine.
The package accepts the same camel-case JSON models as `@iqb/responses` and has
no Node.js runtime dependency. Its narrower regex and SOLVER contracts do not
establish full behavioral parity with the stable JavaScript package. The two
packages have independent versions and release decisions.

## Installation

```bash
dotnet add package Iqb.Responses --version 5.2.2-preview.1
```

## Supported frameworks

| Target | Runs on | Dependencies |
|---|---|---|
| `net10.0` | .NET 10 and later | none |
| `netstandard2.0` | .NET Framework 4.6.2 or later (tested with 4.8) and other .NET Standard 2.0 runtimes | `System.Text.Json` 10.0.0 |

Both targets expose the same API. Results can differ between runtimes only
where they depend on the runtime's floating-point math library or Unicode
data: SOLVER functions other than `cbrt` and `log2` (see
[SOLVER compatibility](#solver-compatibility)), and case mapping and character
classification, whose Unicode data is older on .NET Framework.

## Code a complete response set

```csharp
using System.Text.Json;
using Iqb.Responses;

var scheme = CodingScheme.Parse(File.ReadAllText("coding-scheme.json"));
var responses = JsonSerializer.Deserialize<List<Response>>(
    File.ReadAllText("responses.json"),
    IqbJson.Options) ?? [];

var result = CodingSchemeFactory.Code(
    responses,
    scheme.VariableCodings,
    error => Console.Error.WriteLine(error));
```

## Code one response

```csharp
var coding = CodingFactory.CreateCodingVariable("A1");
var result = CodingFactory.Code(
    new Response
    {
        Id = "A1",
        Status = ResponseStatus.ValueChanged,
        Value = "answer"
    },
    coding);
```

`CodingFactory` and `CodingSchemeFactory` never mutate caller-owned inputs.
The package includes coding, derivation, validation, dependency inspection,
base-variable resolution and the SIMPLE/EXTENDED text renderers.
Native numeric `ValueArrayPos` assignments (for example `0` or `1m`) are
normalized to the same numeric representation as JSON input. An omitted
VariableInfo `multiple` remains unknown (`bool?`); explicit `false` still
declares a scalar variable.

## SOLVER compatibility

The native parser supports numbers, `null`, `true`/`false`, parentheses,
arithmetic, comparisons, ternary expressions and the documented IQB
placeholder, fragment and policy syntax. It also supports the scalar constants
`pi`/`PI`, `e`/`E`, `tau`, `phi`, `Infinity`, `NaN` and these functions:

- `abs`, `sqrt`, `cbrt`, `ceil`, `floor`, `fix`, `round`, `sign`
- `min`, `max`, `gcd`, `pow`, `mod`, `square`, `cube`, `nthRoot`
- `exp`, `log`, `log10`, `log2`
- `sin`, `cos`, `tan`, `asin`, `acos`, `atan`, `atan2`, `hypot`

Conditional expressions execute only their selected branch. Comparison chains
compare adjacent operands, including mixed equality/ordering operators, and
stop evaluating operands after the first false comparison.

Matrices, units, assignments, user-defined functions, complex values and other
unrestricted `mathjs` features are not supported. Unsupported syntax and
non-finite final results produce `DERIVE_ERROR`. `cbrt` and `log2` use ports of
the fdlibm implementations that V8 uses, so they compute the same results on
every target. Transcendental results can still differ from V8 by one final
IEEE-754 bit because the runtimes use different math implementations; V8's
`log2` itself differs by one bit between platforms for some inputs. Differential tests allow at most
one IEEE-754 ULP for a direct, finite result using `exp`, `log`, `log10`, `log2`,
trigonometric or `hypot` functions. Status, error and downstream coding results remain exact
comparisons. `gcd` requires at least two finite integer arguments and remains
an exact comparison.

## Number, casing and regular-expression compatibility

Number-to-string conversion uses JavaScript thresholds and exponent notation,
and Unicode lowercasing follows ECMAScript default case conversion. Rule
`MATCH_REGEX` in this preview accepts a portable ASCII subset: character classes,
groups, alternation and ordinary quantifiers are supported. Lookaround,
backreferences, Unicode property classes, Unicode/hex escapes and non-ASCII
pattern text produce the .NET-specific validation problem
`RULE_REGEX_UNSUPPORTED` with `breaking = true`. If an unvalidated scheme
reaches the rule engine, it returns `CODING_ERROR` and reports a
`NotSupportedException` through the error callback. Syntactically invalid
patterns within the subset produce `RULE_REGEX_INVALID` during validation.

The supported subset translates dot, anchors, word classes/boundaries and
whitespace to the JavaScript rules. `IGNORE_CASE` uses ASCII case pairs without
the Unicode `u` flag or dependence on the current .NET culture. Numeric and
string normalization use the ECMAScript whitespace set, including BOM and
excluding NEL.

`fragmenting` uses the same portable subset and additionally supports ASCII
named capture groups. Fragments retain their source order and distinguish a
nonparticipating group from a captured empty string. Unsupported and malformed
fragment patterns produce `FRAGMENT_REGEX_UNSUPPORTED` and
`FRAGMENT_REGEX_INVALID`, respectively; bypassing validation produces
`CODING_ERROR`. These fragment diagnostics are specific to the .NET preview.

These restrictions apply only to this .NET preview. The JavaScript package
retains its native `RegExp` behavior, including non-ASCII patterns, lookaround,
backreferences and Unicode/hex escapes. Applications must validate a scheme
against the engine that will execute it.
