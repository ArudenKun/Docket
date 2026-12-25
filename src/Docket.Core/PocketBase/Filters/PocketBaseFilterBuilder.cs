using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PocketBase.SDK;

namespace Docket.Core.PocketBase.Filters;

public enum FilterOperator
{
    Equal,
    NotEqual,
    GreaterThan,
    GreaterThanOrEqual,
    LessThan,
    LessThanOrEqual,
}

public static class PocketBaseFilterBuilder
{
    public static PocketBaseFilterBuilder<T> Create<T>()
        where T : notnull => PocketBaseFilterBuilder<T>.Create();
}

/// <summary>
/// Strongly typed fluent builder for PocketBase record filter strings.
/// Supports nested relation traversal, array/multi-value operators (?= / ?~),
/// field modifiers (:isset, :length, :lower), logical grouping, and safe escaping.
/// </summary>
public sealed class PocketBaseFilterBuilder<T>
    where T : notnull
{
    private readonly StringBuilder _buffer = new();
    private readonly Func<MemberInfo, string> _nameResolver;
    private bool _hasConditions;
    private string _pendingOperator = "&&";

    private PocketBaseFilterBuilder(Func<MemberInfo, string>? nameResolver)
    {
        _nameResolver = nameResolver ?? DefaultNameResolver;
    }

    public static PocketBaseFilterBuilder<T> Create(
        Func<MemberInfo, string>? propertyNameResolver = null
    ) => new(propertyNameResolver);

    // --- Logical Combinators & Grouping ---

    public PocketBaseFilterBuilder<T> And()
    {
        _pendingOperator = "&&";
        return this;
    }

    public PocketBaseFilterBuilder<T> Or()
    {
        _pendingOperator = "||";
        return this;
    }

    public PocketBaseFilterBuilder<T> Group(Action<PocketBaseFilterBuilder<T>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        var nested = new PocketBaseFilterBuilder<T>(_nameResolver);
        configure(nested);

        var inner = nested.Build();
        if (!string.IsNullOrEmpty(inner))
        {
            AppendRaw($"({inner})");
        }
        else
        {
            // Prevent a preceding .Or() from leaking onto the next unrelated condition
            _pendingOperator = "&&";
        }

        return this;
    }

    public PocketBaseFilterBuilder<T> AndGroup(Action<PocketBaseFilterBuilder<T>> configure) =>
        And().Group(configure);

    public PocketBaseFilterBuilder<T> OrGroup(Action<PocketBaseFilterBuilder<T>> configure) =>
        Or().Group(configure);

    /// <summary>
    /// Conditionally applies filter clauses without breaking the fluent chain.
    /// </summary>
    public PocketBaseFilterBuilder<T> When(
        bool condition,
        Action<PocketBaseFilterBuilder<T>> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);
        if (condition)
        {
            configure(this);
        }
        return this;
    }

    // --- Equality ---

    public PocketBaseFilterBuilder<T> Equal<TProp>(
        Expression<Func<T, TProp>> selector,
        TProp value
    ) => AppendCondition(ResolveMemberPath(selector), "=", FormatValue(value));

    public PocketBaseFilterBuilder<T> NotEqual<TProp>(
        Expression<Func<T, TProp>> selector,
        TProp value
    ) => AppendCondition(ResolveMemberPath(selector), "!=", FormatValue(value));

    public PocketBaseFilterBuilder<T> IsNull<TProp>(Expression<Func<T, TProp>> selector) =>
        AppendCondition(ResolveMemberPath(selector), "=", "null");

    public PocketBaseFilterBuilder<T> IsNotNull<TProp>(Expression<Func<T, TProp>> selector) =>
        AppendCondition(ResolveMemberPath(selector), "!=", "null");

    public PocketBaseFilterBuilder<T> IsEmpty<TProp>(Expression<Func<T, TProp>> selector) =>
        AppendCondition(ResolveMemberPath(selector), "=", "''");

    public PocketBaseFilterBuilder<T> IsNotEmpty<TProp>(Expression<Func<T, TProp>> selector) =>
        AppendCondition(ResolveMemberPath(selector), "!=", "''");

    // --- Comparisons (non-nullable & nullable value types) ---

    public PocketBaseFilterBuilder<T> GreaterThan<TProp>(
        Expression<Func<T, TProp>> selector,
        TProp value
    )
        where TProp : IComparable =>
        AppendCondition(ResolveMemberPath(selector), ">", FormatValue(value));

    public PocketBaseFilterBuilder<T> GreaterThan<TProp>(
        Expression<Func<T, TProp?>> selector,
        TProp value
    )
        where TProp : struct, IComparable =>
        AppendCondition(ResolveMemberPath(selector), ">", FormatValue(value));

    public PocketBaseFilterBuilder<T> GreaterThanOrEqual<TProp>(
        Expression<Func<T, TProp>> selector,
        TProp value
    )
        where TProp : IComparable =>
        AppendCondition(ResolveMemberPath(selector), ">=", FormatValue(value));

    public PocketBaseFilterBuilder<T> GreaterThanOrEqual<TProp>(
        Expression<Func<T, TProp?>> selector,
        TProp value
    )
        where TProp : struct, IComparable =>
        AppendCondition(ResolveMemberPath(selector), ">=", FormatValue(value));

    public PocketBaseFilterBuilder<T> LessThan<TProp>(
        Expression<Func<T, TProp>> selector,
        TProp value
    )
        where TProp : IComparable =>
        AppendCondition(ResolveMemberPath(selector), "<", FormatValue(value));

    public PocketBaseFilterBuilder<T> LessThan<TProp>(
        Expression<Func<T, TProp?>> selector,
        TProp value
    )
        where TProp : struct, IComparable =>
        AppendCondition(ResolveMemberPath(selector), "<", FormatValue(value));

    public PocketBaseFilterBuilder<T> LessThanOrEqual<TProp>(
        Expression<Func<T, TProp>> selector,
        TProp value
    )
        where TProp : IComparable =>
        AppendCondition(ResolveMemberPath(selector), "<=", FormatValue(value));

    public PocketBaseFilterBuilder<T> LessThanOrEqual<TProp>(
        Expression<Func<T, TProp?>> selector,
        TProp value
    )
        where TProp : struct, IComparable =>
        AppendCondition(ResolveMemberPath(selector), "<=", FormatValue(value));

    public PocketBaseFilterBuilder<T> CompareFields<TProp>(
        Expression<Func<T, TProp>> leftSelector,
        FilterOperator op,
        Expression<Func<T, TProp>> rightSelector
    ) =>
        AppendCondition(
            ResolveMemberPath(leftSelector),
            ToOperatorSymbol(op),
            ResolveMemberPath(rightSelector)
        );

    // --- String Matching (~ / !~) ---
    // Note: PocketBase auto-wraps operands without '%' as '%value%'.

    public PocketBaseFilterBuilder<T> Contains(
        Expression<Func<T, string?>> selector,
        string value
    ) => AppendCondition(ResolveMemberPath(selector), "~", FormatValue(value));

    public PocketBaseFilterBuilder<T> NotContains(
        Expression<Func<T, string?>> selector,
        string value
    ) => AppendCondition(ResolveMemberPath(selector), "!~", FormatValue(value));

    public PocketBaseFilterBuilder<T> StartsWith(
        Expression<Func<T, string?>> selector,
        string value
    ) => AppendCondition(ResolveMemberPath(selector), "~", $"'{EscapeString(value)}%'");

    public PocketBaseFilterBuilder<T> EndsWith(
        Expression<Func<T, string?>> selector,
        string value
    ) => AppendCondition(ResolveMemberPath(selector), "~", $"'%{EscapeString(value)}'");

    // --- Collection / Set Helpers ---

    public PocketBaseFilterBuilder<T> In<TProp>(
        Expression<Func<T, TProp>> selector,
        IEnumerable<TProp> values
    )
    {
        ArgumentNullException.ThrowIfNull(values);
        var path = ResolveMemberPath(selector);
        var items = values.Select(v => $"{path} = {FormatValue(v)}").ToList();

        if (items.Count == 0)
        {
            // Every persisted PocketBase record has a non-empty id, so id = '' matches nothing
            return AppendRaw("id = ''");
        }

        return AppendRaw(items.Count == 1 ? items[0] : $"({string.Join(" || ", items)})");
    }

    public PocketBaseFilterBuilder<T> NotIn<TProp>(
        Expression<Func<T, TProp>> selector,
        IEnumerable<TProp> values
    )
    {
        ArgumentNullException.ThrowIfNull(values);
        var path = ResolveMemberPath(selector);
        var items = values.Select(v => $"{path} != {FormatValue(v)}").ToList();

        if (items.Count == 0)
            return this;

        return AppendRaw(items.Count == 1 ? items[0] : $"({string.Join(" && ", items)})");
    }

    // --- Multi-Value / Array / Relation "Any" Operators (?=, ?!=, ?>, ?~...) ---

    public PocketBaseFilterBuilder<T> AnyEqual<TItem>(
        Expression<Func<T, IEnumerable<TItem>?>> selector,
        TItem value
    ) => AppendCondition(ResolveMemberPath(selector), "?=", FormatValue(value));

    public PocketBaseFilterBuilder<T> AnyNotEqual<TItem>(
        Expression<Func<T, IEnumerable<TItem>?>> selector,
        TItem value
    ) => AppendCondition(ResolveMemberPath(selector), "?!=", FormatValue(value));

    public PocketBaseFilterBuilder<T> AnyGreaterThan<TItem>(
        Expression<Func<T, IEnumerable<TItem>?>> selector,
        TItem value
    )
        where TItem : IComparable =>
        AppendCondition(ResolveMemberPath(selector), "?>", FormatValue(value));

    public PocketBaseFilterBuilder<T> AnyGreaterThanOrEqual<TItem>(
        Expression<Func<T, IEnumerable<TItem>?>> selector,
        TItem value
    )
        where TItem : IComparable =>
        AppendCondition(ResolveMemberPath(selector), "?>=", FormatValue(value));

    public PocketBaseFilterBuilder<T> AnyLessThan<TItem>(
        Expression<Func<T, IEnumerable<TItem>?>> selector,
        TItem value
    )
        where TItem : IComparable =>
        AppendCondition(ResolveMemberPath(selector), "?<", FormatValue(value));

    public PocketBaseFilterBuilder<T> AnyLessThanOrEqual<TItem>(
        Expression<Func<T, IEnumerable<TItem>?>> selector,
        TItem value
    )
        where TItem : IComparable =>
        AppendCondition(ResolveMemberPath(selector), "?<=", FormatValue(value));

    public PocketBaseFilterBuilder<T> AnyContains(
        Expression<Func<T, IEnumerable<string>?>> selector,
        string value
    ) => AppendCondition(ResolveMemberPath(selector), "?~", FormatValue(value));

    public PocketBaseFilterBuilder<T> AnyNotContains(
        Expression<Func<T, IEnumerable<string>?>> selector,
        string value
    ) => AppendCondition(ResolveMemberPath(selector), "?!~", FormatValue(value));

    // --- Field Modifiers (:isset, :length, :lower) ---

    public PocketBaseFilterBuilder<T> IsSet<TProp>(
        Expression<Func<T, TProp>> selector,
        bool isSet = true
    ) => AppendCondition($"{ResolveMemberPath(selector)}:isset", "=", isSet ? "true" : "false");

    public PocketBaseFilterBuilder<T> Length<TProp>(
        Expression<Func<T, TProp>> selector,
        FilterOperator op,
        int length
    ) =>
        AppendCondition(
            $"{ResolveMemberPath(selector)}:length",
            ToOperatorSymbol(op),
            length.ToString(CultureInfo.InvariantCulture)
        );

    public PocketBaseFilterBuilder<T> LowerEqual(
        Expression<Func<T, string?>> selector,
        string value
    ) => AppendCondition($"{ResolveMemberPath(selector)}:lower", "=", FormatValue(value));

    // --- Escape Hatch (e.g., PocketBase macros like @now or @todayStart) ---

    public PocketBaseFilterBuilder<T> CompareMacro<TProp>(
        Expression<Func<T, TProp>> selector,
        FilterOperator op,
        string macro
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(macro);
        return AppendCondition(ResolveMemberPath(selector), ToOperatorSymbol(op), macro.Trim());
    }

    public PocketBaseFilterBuilder<T> WhereRaw(string rawExpression) => AppendRaw(rawExpression);

    // --- Output ---

    public string Build() => PocketBaseFilter.Build(_buffer.ToString(), null);

    public override string ToString() => Build();

    public static implicit operator string(PocketBaseFilterBuilder<T>? builder) =>
        builder?.Build() ?? string.Empty;

    // --- Internals ---

    private PocketBaseFilterBuilder<T> AppendCondition(
        string field,
        string op,
        string formattedValue
    ) => AppendRaw($"{field} {op} {formattedValue}");

    private PocketBaseFilterBuilder<T> AppendRaw(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return this;

        if (_hasConditions)
        {
            _buffer.Append(' ').Append(_pendingOperator).Append(' ');
        }

        _buffer.Append(expression);
        _hasConditions = true;
        _pendingOperator = "&&";
        return this;
    }

    private string ResolveMemberPath(LambdaExpression expression)
    {
        Expression? current = expression.Body;
        var segments = new Stack<string>();

        while (current is not null)
        {
            if (
                current is UnaryExpression unary
                && (
                    unary.NodeType == ExpressionType.Convert
                    || unary.NodeType == ExpressionType.ConvertChecked
                )
            )
            {
                current = unary.Operand;
                continue;
            }

            if (current is MemberExpression memberExpr)
            {
                segments.Push(_nameResolver(memberExpr.Member));
                current = memberExpr.Expression;
                continue;
            }

            break;
        }

        if (segments.Count == 0 || current is not ParameterExpression)
        {
            throw new ArgumentException(
                $"Expression '{expression}' must be a property or field chain (e.g., x => x.Title or x => x.Author.Name).",
                nameof(expression)
            );
        }

        return string.Join(".", segments);
    }

    private static string DefaultNameResolver(MemberInfo member)
    {
        var jsonAttr = member.GetCustomAttribute<JsonPropertyNameAttribute>();
        if (!string.IsNullOrWhiteSpace(jsonAttr?.Name))
            return jsonAttr.Name;

        return JsonNamingPolicy.CamelCase.ConvertName(member.Name);
    }

    private static string FormatValue(object? value) =>
        value switch
        {
            null => "null",
            bool b => b ? "true" : "false",
            string s => $"'{EscapeString(s)}'",
            char c => $"'{EscapeString(c.ToString())}'",
            DateTime dt => FormatDateTime(dt),
            DateTimeOffset dto => FormatDateTime(dto.UtcDateTime),
            DateOnly d => $"'{d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}'",
            Enum e => $"'{EscapeString(e.ToString())}'",
            sbyte
            or byte
            or short
            or ushort
            or int
            or uint
            or long
            or ulong
            or float
            or double
            or decimal => ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture),
            IFormattable f => $"'{EscapeString(f.ToString(null, CultureInfo.InvariantCulture))}'",
            _ => $"'{EscapeString(value.ToString() ?? string.Empty)}'",
        };

    private static string FormatDateTime(DateTime dt)
    {
        var utc = dt.Kind == DateTimeKind.Local ? dt.ToUniversalTime() : dt;
        return $"'{utc.ToString("yyyy-MM-dd HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)}'";
    }

    private static string EscapeString(string value) =>
        value.Replace("\\", "\\\\").Replace("'", "\\'");

    private static string ToOperatorSymbol(FilterOperator op) =>
        op switch
        {
            FilterOperator.Equal => "=",
            FilterOperator.NotEqual => "!=",
            FilterOperator.GreaterThan => ">",
            FilterOperator.GreaterThanOrEqual => ">=",
            FilterOperator.LessThan => "<",
            FilterOperator.LessThanOrEqual => "<=",
            _ => throw new ArgumentOutOfRangeException(nameof(op), op, null),
        };
}
