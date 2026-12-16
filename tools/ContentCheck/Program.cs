using LifeForEasy.Core.Catalog;
using LifeForEasy.Core.Guides;

var root = args.Length > 0 ? args[0] : "content";

Console.WriteLine("=== 软件目录 ===");
var catalogPath = Path.Combine(root, "catalog", "catalog.json");
if (File.Exists(catalogPath))
{
    var result = CatalogLoader.LoadFromFile(catalogPath);
    Console.WriteLine($"条目数: {result.Items.Count}");
    Console.WriteLine($"错误数: {result.Errors.Count}");
    foreach (var e in result.Errors) Console.WriteLine($"  ! {e}");
    Console.WriteLine($"分类: {string.Join("、", result.Categories)}");
    Console.WriteLine();
    foreach (var item in result.Items.Take(5))
    {
        Console.WriteLine($"  {item.Name} [{item.SourceKind}] → {item.PrimaryUrl}");
    }
    if (result.Items.Count > 5) Console.WriteLine($"  ...共 {result.Items.Count} 项");
}
else
{
    Console.WriteLine($"未找到: {catalogPath}");
}

Console.WriteLine();
Console.WriteLine("=== 显卡引导 ===");
var guides = new GuideCatalog();
foreach (var name in new[] { "nvidia.json", "amd.json", "intel.json" })
{
    var path = Path.Combine(root, "guides", name);
    if (File.Exists(path)) guides.LoadFromFile(path);
    else Console.WriteLine($"  未找到: {name}");
}

Console.WriteLine($"总条目数: {guides.All.Count}");
Console.WriteLine($"错误数: {guides.LoadErrors.Count}");
foreach (var e in guides.LoadErrors) Console.WriteLine($"  ! {e}");
Console.WriteLine();

foreach (var vendorGroup in guides.All.GroupBy(g => g.Vendor))
{
    Console.WriteLine($"  {vendorGroup.Key}: {vendorGroup.Count()} 条");
    foreach (var section in GuideCatalog.GroupBySection(vendorGroup.ToList()))
    {
        Console.WriteLine($"    [{section.Name}] {section.Entries.Count} 条");
    }
}

Console.WriteLine();
Console.WriteLine("=== 社区贡献统计 ===");
Console.WriteLine($"社区贡献: {guides.All.Count(g => g.IsCommunityContribution)} 条");
Console.WriteLine($"官方预置: {guides.All.Count(g => !g.IsCommunityContribution)} 条");