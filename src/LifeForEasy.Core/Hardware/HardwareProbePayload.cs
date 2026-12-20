namespace LifeForEasy.Core.Hardware;

/// <summary>
/// 管理员权限下硬件采集结果的 JSON 传输载荷。
///
/// 只包含简单公共属性与可变 <see cref="List{T}"/>，不依赖 record 主构造器、
/// init 访问器或 <see cref="IReadOnlyList{T}"/> 等接口集合的构造期绑定，
/// 提权助手与主进程使用 System.Text.Json 默认选项即可稳定序列化、反序列化。
/// 业务与展示层仍统一使用 <see cref="HardwareReport"/>。
/// </summary>
public sealed class HardwareProbePayload
{
    /// <summary>采集到的分组。JSON 中可能缺失或为 null，读取时按空处理。</summary>
    public List<HardwareProbeGroup>? Groups { get; set; }

    /// <summary>把统一分组报告转成可稳定往返的传输载荷。纯函数，不触碰系统。</summary>
    public static HardwareProbePayload FromReport(HardwareReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var payload = new HardwareProbePayload { Groups = new List<HardwareProbeGroup>() };
        foreach (var group in report.Groups)
        {
            var groupPayload = new HardwareProbeGroup
            {
                Key = group.Key,
                Title = group.Title,
                Fields = new List<HardwareProbeField>(),
            };

            foreach (var field in group.Fields)
            {
                groupPayload.Fields.Add(new HardwareProbeField
                {
                    Name = field.Name,
                    Value = field.Value,
                    Source = field.Source,
                    Status = field.EffectiveStatus.ToString(),
                });
            }

            payload.Groups.Add(groupPayload);
        }

        return payload;
    }

    /// <summary>
    /// 把传输载荷还原成统一分组报告。缺失/为 null 的分组或字段按空字符串补齐，
    /// 保持“字段缺失显示未知、权限不足保留权限不足”的既有约定。
    /// </summary>
    public HardwareReport ToReport()
    {
        var groups = new List<HardwareGroup>();
        if (Groups is null)
        {
            return new HardwareReport(groups);
        }

        foreach (var group in Groups)
        {
            if (group is null)
            {
                continue;
            }

            var fields = new List<HardwareField>();
            if (group.Fields is not null)
            {
                foreach (var field in group.Fields)
                {
                    if (field is null)
                    {
                        continue;
                    }

                    fields.Add(new HardwareField(
                        field.Name ?? string.Empty,
                        field.Value ?? string.Empty,
                        field.Source ?? string.Empty,
                        HardwareCollectionStatusRules.Parse(field.Status)));
                }
            }

            groups.Add(new HardwareGroup(
                group.Key ?? string.Empty,
                group.Title ?? string.Empty,
                fields));
        }

        return new HardwareReport(groups);
    }
}

/// <summary>管理员硬件采集载荷中的一个分组（仅用于 JSON 传输）。</summary>
public sealed class HardwareProbeGroup
{
    /// <summary>分组键。</summary>
    public string? Key { get; set; }

    /// <summary>分组标题。</summary>
    public string? Title { get; set; }

    /// <summary>分组内的字段。</summary>
    public List<HardwareProbeField>? Fields { get; set; }
}

/// <summary>管理员硬件采集载荷中的一个字段（仅用于 JSON 传输）。</summary>
public sealed class HardwareProbeField
{
    /// <summary>字段显示名。</summary>
    public string? Name { get; set; }

    /// <summary>字段值；“权限不足”原样回传。</summary>
    public string? Value { get; set; }

    /// <summary>取值来源。</summary>
    public string? Source { get; set; }

    /// <summary>
    /// 字段采集状态码（<see cref="HardwareCollectionStatus"/> 的字符串形式）。
    /// 旧版载荷无此字段时按 Unknown 处理，并由 ToReport 根据展示文本推断，保持向后兼容。
    /// </summary>
    public string? Status { get; set; }
}
