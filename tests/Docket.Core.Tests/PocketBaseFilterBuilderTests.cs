using System.Text.Json.Serialization;
using Docket.Core.PocketBase.Filters;

namespace Docket.Core.Tests;

public class PocketBaseFilterBuilderTests
{
    private sealed class Author
    {
        public string Name { get; set; } = string.Empty;
        public IEnumerable<string>? Tags { get; set; }
    }

    private sealed class Record
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("display_name")]
        public string DisplayName { get; set; } = string.Empty;

        public string? OtherName { get; set; }
        public int Age { get; set; }
        public int? Score { get; set; }
        public bool Active { get; set; }
        public DateTime Created { get; set; }
        public Author? Owner { get; set; }
        public IEnumerable<string>? Tags { get; set; }
        public IEnumerable<int>? Scores { get; set; }
    }

    [Fact]
    public void Equality_comparisons_null_checks_and_escaping()
    {
        var filter = PocketBaseFilterBuilder
            .Create<Record>()
            .Equal(x => x.Name, "O'Brien\\test")
            .And()
            .NotEqual(x => x.Age, 32)
            .And()
            .GreaterThan(x => x.Age, 20)
            .And()
            .GreaterThanOrEqual(x => x.Score, 5)
            .And()
            .LessThan(x => x.Created, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc))
            .And()
            .LessThanOrEqual(x => x.Score, 100);

        Assert.Equal(
            "name = 'O\\'Brien\\\\test' && age != 32 && age > 20 && score >= 5 && created < '2026-01-02 03:04:05.000Z' && score <= 100",
            filter.Build()
        );

        Assert.Equal(
            "owner = null",
            PocketBaseFilterBuilder.Create<Record>().IsNull(x => x.Owner).Build()
        );
        Assert.Equal(
            "display_name != null",
            PocketBaseFilterBuilder.Create<Record>().IsNotNull(x => x.DisplayName).Build()
        );
        Assert.Equal(
            "name = ''",
            PocketBaseFilterBuilder.Create<Record>().IsEmpty(x => x.Name).Build()
        );
        Assert.Equal(
            "otherName != ''",
            PocketBaseFilterBuilder.Create<Record>().IsNotEmpty(x => x.OtherName).Build()
        );
        Assert.Equal(
            "active = true",
            PocketBaseFilterBuilder.Create<Record>().Equal(x => x.Active, true).Build()
        );
        Assert.Equal(
            "score = null",
            PocketBaseFilterBuilder.Create<Record>().Equal(x => x.Score, null).Build()
        );
        Assert.Equal(
            "created != ''",
            PocketBaseFilterBuilder.Create<Record>().IsNotEmpty(x => x.Created).Build()
        );
    }

    [Fact]
    public void Multi_value_comparison_operators_and_nested_array_paths()
    {
        var filter = PocketBaseFilterBuilder
            .Create<Record>()
            .AnyEqual(x => x.Tags, "urgent")
            .And()
            .AnyNotEqual(x => x.Tags, "done")
            .And()
            .AnyGreaterThan(x => x.Scores, 1)
            .And()
            .AnyGreaterThanOrEqual(x => x.Scores, 2)
            .And()
            .AnyLessThan(x => x.Scores, 9)
            .And()
            .AnyLessThanOrEqual(x => x.Scores, 8)
            .And()
            .AnyGreaterThanOrEqual(x => x.Owner!.Tags, "a")
            .And()
            .AnyNotContains(x => x.Owner!.Tags, "b");

        Assert.Equal(
            "tags ?= 'urgent' && tags ?!= 'done' && scores ?> 1 && scores ?>= 2 && scores ?< 9 && scores ?<= 8 && owner.tags ?>= 'a' && owner.tags ?!~ 'b'",
            filter.Build()
        );
    }

    [Fact]
    public void Logical_combinators_grouping_and_conditionals()
    {
        var filter = PocketBaseFilterBuilder
            .Create<Record>()
            .Equal(x => x.Active, true)
            .Or()
            .Group(g => g.Equal(x => x.Name, "a").And().Equal(x => x.Age, 4))
            .When(false, b => b.Equal(x => x.Name, "ignored"))
            .When(true, b => b.Or().Equal(x => x.Age, 9));

        Assert.Equal("active = true || (name = 'a' && age = 4) || age = 9", filter.Build());

        var emptyGroup = PocketBaseFilterBuilder
            .Create<Record>()
            .Equal(x => x.Name, "one")
            .Or()
            .Group(_ => { })
            .Equal(x => x.Name, "two");
        Assert.Equal("name = 'one' && name = 'two'", emptyGroup.Build());
    }

    [Fact]
    public void String_collection_and_array_operators()
    {
        var filter = PocketBaseFilterBuilder
            .Create<Record>()
            .Contains(x => x.Name, "abc")
            .And()
            .NotContains(x => x.Name, "def")
            .And()
            .StartsWith(x => x.Name, "pre'")
            .And()
            .EndsWith(x => x.Name, "suf")
            .And()
            .AnyContains(x => x.Tags, "tag")
            .And()
            .AnyNotContains(x => x.Tags, "other");

        Assert.Equal(
            "name ~ 'abc' && name !~ 'def' && name ~ 'pre\\'%' && name ~ '%suf' && tags ?~ 'tag' && tags ?!~ 'other'",
            filter.Build()
        );

        Assert.Equal(
            "(id = 'a' || id = 'b')",
            PocketBaseFilterBuilder.Create<Record>().In(x => x.Id, ["a", "b"]).Build()
        );
        Assert.Equal(
            "id = 'a' && (name != 'y' && name != 'z')",
            PocketBaseFilterBuilder
                .Create<Record>()
                .In(x => x.Id, ["a"])
                .And()
                .NotIn(x => x.Name, ["y", "z"])
                .Build()
        );
        Assert.Equal("id = ''", PocketBaseFilterBuilder.Create<Record>().In(x => x.Id, []).Build());
        Assert.Equal(
            "name = 'x'",
            PocketBaseFilterBuilder
                .Create<Record>()
                .Equal(x => x.Name, "x")
                .NotIn(x => x.Id, [])
                .Build()
        );
    }

    [Fact]
    public void Field_modifiers_compare_fields_and_macros()
    {
        var filter = PocketBaseFilterBuilder
            .Create<Record>()
            .IsSet(x => x.Name)
            .And()
            .Length(x => x.Name, FilterOperator.GreaterThan, 3)
            .And()
            .LowerEqual(x => x.DisplayName, "bob")
            .And()
            .CompareFields(x => x.Name, FilterOperator.Equal, x => x.OtherName)
            .And()
            .CompareMacro(x => x.Created, FilterOperator.LessThan, PocketBaseMacros.Now);

        Assert.Equal(
            "name:isset = true && name:length > 3 && display_name:lower = 'bob' && name = otherName && created < @now",
            filter.Build()
        );

        Assert.Equal(
            "name:isset = false",
            PocketBaseFilterBuilder.Create<Record>().IsSet(x => x.Name, false).Build()
        );

        Assert.Equal(
            "age > 12 && raw = true",
            PocketBaseFilterBuilder
                .Create<Record>()
                .GreaterThan(x => x.Age, 12)
                .WhereRaw("raw = true")
                .Build()
        );

        string implicitString = PocketBaseFilterBuilder.Create<Record>().Equal(x => x.Name, "x");
        Assert.Equal("name = 'x'", implicitString);
        Assert.Equal(
            "name = 'x'",
            PocketBaseFilterBuilder.Create<Record>().Equal(x => x.Name, "x").ToString()
        );
    }

    [Fact]
    public void Nested_paths_custom_names_and_invalid_expressions()
    {
        Assert.Equal(
            "owner.name = 'Ada'",
            PocketBaseFilterBuilder.Create<Record>().Equal(x => x.Owner!.Name, "Ada").Build()
        );

        Assert.Equal(
            "F_Name = 'x'",
            PocketBaseFilterBuilder<Record>
                .Create(member => "F_" + member.Name)
                .Equal(x => x.Name, "x")
                .Build()
        );

        Assert.Equal(string.Empty, string.Empty);
        Assert.Equal(
            "name = 'x'",
            PocketBaseFilterBuilder.Create<Record>().WhereRaw("  ").Equal(x => x.Name, "x").Build()
        );

        var exception = Assert.Throws<ArgumentException>(() =>
            PocketBaseFilterBuilder.Create<Record>().Equal(x => x.Name.ToUpper(), "X")
        );
        Assert.Contains("must be a property or field chain", exception.Message);

        Assert.Throws<ArgumentNullException>(() =>
            PocketBaseFilterBuilder.Create<Record>().Group(null!)
        );
        Assert.Throws<ArgumentException>(() =>
            PocketBaseFilterBuilder
                .Create<Record>()
                .CompareMacro(x => x.Created, FilterOperator.Equal, " ")
        );
    }
}
