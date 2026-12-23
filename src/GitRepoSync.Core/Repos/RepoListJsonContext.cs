using System.Text.Json;
using System.Text.Json.Serialization;

namespace GitRepoSync.Core.Repos;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(RepoList))]
internal sealed partial class RepoListJsonContext : JsonSerializerContext;
