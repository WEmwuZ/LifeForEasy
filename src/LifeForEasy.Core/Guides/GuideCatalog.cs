using System.Text.Json;
using System.Text.Json.Serialization;
using LifeForEasy.Core.Hardware;
using LifeForEasy.Core.Tweaks;

namespace LifeForEasy.Core.Guides;

/// <summary>
/// 显卡引导内容库。内容是数据包，不加载任何代码。
/// </summary>
public sealed class GuideCatalog
{
    private readonly List<GuideEntry> _entries = [];

    /// <summary>内容加载时遇到的问题，供诊断展示。</summary>
    public List<string> LoadErrors { get; } = [];

    /// <summary>登记一条引导内容。</summary>
    public GuideCatalog Add(GuideEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entries.Add(entry);
        return this;
    }

    /// <summary>全部内容。</summary>
    public IReadOnlyList<GuideEntry> All => _entries;

    /// <summary>内容涉及的厂商。</summary>
    public IReadOnlyList<GpuVendor> Vendors
        => _entries.Select(e => e.Vendor).Distinct().ToList();

    /// <summary>按厂商筛选。</summary>
    public IReadOnlyList<GuideEntry> ForVendor(GpuVendor vendor)
        => _entries.Where(e => e.Vendor == vendor).ToList();

    /// <summary>
    /// 按硬件探测结果返回应展示的内容。
    /// 双显卡机型返回多个厂商的内容，顺序与探测到的厂商一致。
    /// </summary>
    public IReadOnlyList<GuideEntry> ForSnapshot(HardwareSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return ForVendors(snapshot.DetectedVendors);
    }

    /// <summary>
    /// 按厂商列表返回应展示的内容，顺序与传入的厂商顺序一致。
    /// 诊断结果可用 <see cref="GpuGuideDiagnosis.RelevantVendors"/> 作为来源（含注册表兜底命中的厂商）。
    /// </summary>
    public IReadOnlyList<GuideEntry> ForVendors(IReadOnlyList<GpuVendor> vendors)
    {
        ArgumentNullException.ThrowIfNull(vendors);
        var result = new List<GuideEntry>();
        foreach (var vendor in vendors)
        {
            result.AddRange(ForVendor(vendor));
        }

        return result;
    }

    /// <summary>按板块分组，保持内容包里的原始顺序。</summary>
    public static IReadOnlyList<GuideSection> GroupBySection(IReadOnlyList<GuideEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var order = new List<string>();
        var buckets = new Dictionary<string, List<GuideEntry>>(StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            if (!buckets.TryGetValue(entry.Section, out var list))
            {
                list = [];
                buckets[entry.Section] = list;
                order.Add(entry.Section);
            }

            list.Add(entry);
        }

        return order.Select(s => new GuideSection(s, buckets[s])).ToList();
    }

    /// <summary>从 JSON 文本解析单个厂商的内容包。</summary>
    public GuideCatalog LoadFromJson(string json)
    {
        GuideDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<GuideDocument>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            LoadErrors.Add($"JSON 解析失败：{ex.Message}");
            return this;
        }

        if (document?.Entries is null || document.Entries.Count == 0)
        {
            LoadErrors.Add("内容包为空");
            return this;
        }

        if (!Enum.TryParse<GpuVendor>(document.Vendor, ignoreCase: true, out var vendor))
        {
            LoadErrors.Add($"未知厂商：{document.Vendor}");
            return this;
        }

        foreach (var dto in document.Entries)
        {
            var entry = Validate(dto, vendor);
            if (entry is not null)
            {
                _entries.Add(entry);
            }
        }

        return this;
    }

    /// <summary>从文件加载。</summary>
    public GuideCatalog LoadFromFile(string path)
    {
        try
        {
            return LoadFromJson(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LoadErrors.Add($"无法读取 {Path.GetFileName(path)}：{ex.Message}");
            return this;
        }
    }

    private GuideEntry? Validate(GuideDto dto, GpuVendor vendor)
    {
        if (string.IsNullOrWhiteSpace(dto.Id) || string.IsNullOrWhiteSpace(dto.Title))
        {
            LoadErrors.Add("内容条目缺少 id 或 title");
            return null;
        }

        if (!IsHttpsUrl(dto.OfficialUrl))
        {
            LoadErrors.Add($"{dto.Id} 的 officialUrl 不是合法 https 地址");
            return null;
        }

        if (!string.IsNullOrWhiteSpace(dto.SecondaryUrl) && !IsHttpsUrl(dto.SecondaryUrl))
        {
            LoadErrors.Add($"{dto.Id} 的 secondaryUrl 不是合法 https 地址");
            return null;
        }

        if (!DateOnly.TryParse(dto.VerifiedOn, out var verified))
        {
            LoadErrors.Add($"{dto.Id} 的 verifiedOn 无法解析：{dto.VerifiedOn}");
            return null;
        }

        var risk = Enum.TryParse<RiskLevel>(dto.RiskLevel, ignoreCase: true, out var parsed)
            ? parsed
            : RiskLevel.Safe;

        return new GuideEntry(
            dto.Id,
            vendor,
            dto.Title,
            dto.Section ?? "其他",
            dto.Body ?? string.Empty,
            // IsHttpsUrl 已确保非空，这里显式断言以消除可空警告。
            dto.OfficialUrl!,
            dto.SecondaryUrl,
            dto.Contributor ?? "未知",
            verified,
            risk,
            dto.IsCommunity);
    }

    private static bool IsHttpsUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
           && Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private sealed record GuideDocument(
        string? Vendor,
        string? VendorDisplayName,
        string? UpdatedAt,
        List<GuideDto>? Entries);

    private sealed record GuideDto(
        string? Id,
        string? Title,
        string? Section,
        string? Body,
        string? OfficialUrl,
        string? SecondaryUrl,
        string? Contributor,
        string? VerifiedOn,
        string? RiskLevel,
        [property: JsonPropertyName("isCommunity")] bool IsCommunity);
}

/// <summary>按板块分组后的内容。</summary>
public sealed record GuideSection(string Name, IReadOnlyList<GuideEntry> Entries);