using Docket.Core.PocketBase;
using Docket.Core.PocketBase.Models;
using Docket.Core.PocketBase.Schema;
using PocketBase.SDK;
using PocketBase.SDK.Abstractions;

namespace Docket.Migrations;

internal static class Program
{
    private const string Usage = """
        Usage: Docket.Migrations [options]

        Options:
          --url <url>          PocketBase base URL (env: POCKETBASE_URL)
          --email <email>      Superuser email (env: POCKETBASE_EMAIL)
          --password <pass>    Superuser password (env: POCKETBASE_PASSWORD)
          --dry-run            Show planned changes without applying them
          --prune              Remove undeclared non-system fields
          -h, --help           Show this help
        """;

    public static async Task<int> Main(string[] args)
    {
        try
        {
            var parsed = ParseArguments(args);

            if (parsed.ShowHelp)
            {
                Console.WriteLine(Usage);
                return 0;
            }

            if (parsed.Error is not null)
            {
                Console.Error.WriteLine(parsed.Error);
                Console.Error.WriteLine();
                Console.Error.WriteLine(Usage);
                return 1;
            }

            var options = parsed.Options!;
            var client = PocketBaseClient.Create(
                new PocketBaseOptions { BaseUrl = options.BaseUrl }
            );

            await client
                .SuperUsers.AuthWithPasswordAsync(options.Email, options.Password)
                .ConfigureAwait(false);

            var schemas = PocketBaseSchemaBuilder.DiscoverModels(typeof(PocketBaseModel).Assembly);
            var migrator = new PocketBaseSchemaMigrator(client);
            var plan = await migrator
                .MigrateAsync(
                    schemas,
                    new PocketBaseMigrationOptions
                    {
                        DryRun = options.DryRun,
                        Prune = options.Prune,
                    }
                )
                .ConfigureAwait(false);

            Console.WriteLine(
                options.DryRun ? "Dry run: no changes applied." : "Migration complete."
            );
            PrintPlan(plan);
            return 0;
        }
        catch (PocketBaseException exception)
        {
            Console.Error.WriteLine(
                $"PocketBase error ({exception.Status}): {exception.Message}"
            );
            return 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Migration failed: {exception.Message}");
            return 1;
        }
    }

    private static ParsedArguments ParseArguments(string[] args)
    {
        string? url = null;
        string? email = null;
        string? password = null;
        var dryRun = false;
        var prune = false;

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];

            switch (argument)
            {
                case "-h":
                case "--help":
                    return new ParsedArguments(true, null, null);
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--prune":
                    prune = true;
                    break;
                case "--url":
                case "--email":
                case "--password":
                    if (index + 1 >= args.Length)
                        return new ParsedArguments(false, $"Missing value for {argument}.", null);

                    var value = args[++index];

                    if (argument == "--url")
                        url = value;
                    else if (argument == "--email")
                        email = value;
                    else
                        password = value;
                    break;
                default:
                    if (argument.StartsWith("--url=", StringComparison.Ordinal))
                    {
                        url = argument["--url=".Length..];
                    }
                    else if (argument.StartsWith("--email=", StringComparison.Ordinal))
                    {
                        email = argument["--email=".Length..];
                    }
                    else if (argument.StartsWith("--password=", StringComparison.Ordinal))
                    {
                        password = argument["--password=".Length..];
                    }
                    else
                    {
                        return new ParsedArguments(
                            false,
                            $"Unknown argument '{argument}'.",
                            null
                        );
                    }

                    break;
            }
        }

        url ??= Environment.GetEnvironmentVariable("POCKETBASE_URL");
        email ??= Environment.GetEnvironmentVariable("POCKETBASE_EMAIL");
        password ??= Environment.GetEnvironmentVariable("POCKETBASE_PASSWORD");

        var missing = new List<string>();

        if (string.IsNullOrWhiteSpace(url))
            missing.Add("--url / POCKETBASE_URL");

        if (string.IsNullOrWhiteSpace(email))
            missing.Add("--email / POCKETBASE_EMAIL");

        if (string.IsNullOrWhiteSpace(password))
            missing.Add("--password / POCKETBASE_PASSWORD");

        if (missing.Count > 0)
        {
            return new ParsedArguments(
                false,
                $"Missing required configuration: {string.Join(", ", missing)}.",
                null
            );
        }

        if (
            !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        )
        {
            return new ParsedArguments(false, $"Invalid PocketBase URL '{url}'.", null);
        }

        return new ParsedArguments(
            false,
            null,
            new CliOptions(url.TrimEnd('/'), email!, password!, dryRun, prune)
        );
    }

    private static void PrintPlan(PocketBaseMigrationPlan plan)
    {
        foreach (var collection in plan.Collections)
        {
            var action = collection.Action switch
            {
                PocketBaseCollectionAction.Created => "create",
                PocketBaseCollectionAction.Updated => "update",
                _ => "unchanged",
            };

            Console.WriteLine(
                $"{collection.Name} ({collection.Type.ToString().ToLowerInvariant()}): {action}"
            );

            foreach (var change in collection.RuleChanges)
            {
                Console.WriteLine(
                    $"  ~ {change.Name}: {FormatQuoted(change.OldValue)} -> {FormatQuoted(change.NewValue)}"
                );
            }

            if (collection.ViewQueryChange is { } viewQueryChange)
            {
                Console.WriteLine(
                    $"  ~ {viewQueryChange.Name}: {FormatQuoted(viewQueryChange.OldValue)} -> {FormatQuoted(viewQueryChange.NewValue)}"
                );
            }

            foreach (var change in collection.AuthChanges)
            {
                Console.WriteLine(
                    $"  ~ {change.Name}: {FormatPlain(change.OldValue)} -> {FormatPlain(change.NewValue)}"
                );
            }

            foreach (var field in collection.UpdatedFields)
                Console.WriteLine($"  ~ {field}");

            foreach (var field in collection.AddedFields)
                Console.WriteLine($"  + {field}");

            var removed = collection.RemovedFields.ToHashSet(StringComparer.Ordinal);

            foreach (var field in collection.RemovedFields)
                Console.WriteLine($"  - {field}");

            foreach (var field in collection.UndeclaredFields)
            {
                if (!removed.Contains(field))
                    Console.WriteLine($"  ! {field} (preserved; use --prune to remove)");
            }
        }

        Console.WriteLine(
            $"Summary: {plan.CreatedCount} created, {plan.UpdatedCount} updated, {plan.UnchangedCount} unchanged."
        );
    }

    private static string FormatQuoted(string? value) =>
        value is null ? "null" : $"\"{value}\"";

    private static string FormatPlain(string? value) => value ?? "null";

    private sealed record CliOptions(
        string BaseUrl,
        string Email,
        string Password,
        bool DryRun,
        bool Prune
    );

    private sealed record ParsedArguments(bool ShowHelp, string? Error, CliOptions? Options);
}
