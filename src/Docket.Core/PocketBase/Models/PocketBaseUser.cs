using System.Text.Json.Serialization;
using Docket.Core.PocketBase.Schema;

namespace Docket.Core.PocketBase.Models;

[PocketBaseCollection(
    "users",
    Type = PocketBaseCollectionType.Auth,
    AuthRule = "",
    PasswordAuthEnabled = true,
    IdentityFields = ["email"]
)]
public sealed class PocketBaseUser : PocketBaseModel
{
    [JsonPropertyName("email")]
    public string Email { get; init; } = string.Empty;

    [PocketBaseText]
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    [PocketBaseFile(
        MaxSelect = 1,
        MimeTypes = ["image/jpeg", "image/png", "image/svg+xml", "image/gif", "image/webp"]
    )]
    [JsonPropertyName("avatar")]
    public string Avatar { get; init; } = string.Empty;
}
