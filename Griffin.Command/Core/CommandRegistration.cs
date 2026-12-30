using System.Reflection;
using System.Text.RegularExpressions;

namespace Griffin.Command;

public sealed record CommandRegistration(
    string Name,
    string Description,
    string Usage,
    CommandSource AllowedSources,
    Type CommandType,
    IReadOnlyList<ArgumentRegistration> Arguments,
    string? DescriptionEn = null,
    string? DescriptionZh = null,
    string? DescriptionJa = null);

public sealed record ArgumentRegistration(
    string Name,
    string Description,
    bool Required,
    ArgumentFlags Flags,
    Regex Pattern,
    PropertyInfo Property,
    string? DescriptionEn = null,
    string? DescriptionZh = null,
    string? DescriptionJa = null);
