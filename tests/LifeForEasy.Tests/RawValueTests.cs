using LifeForEasy.Core.Abstractions;
using Xunit;

namespace LifeForEasy.Tests;

/// <summary>原始值的序列化与读写测试。</summary>
public sealed class RawValueTests
{
    [Fact]
    public void 缺省值应序列化为missing()
    {
        Assert.Equal("{\"kind\":\"missing\"}", RawValue.Missing.ToJson());
        Assert.False(RawValue.Missing.Exists);
    }

    [Fact]
    public void Dword值应能往返序列化()
    {
        var original = RawValue.Dword(42);
        var restored = RawValue.FromJson(original.ToJson());

        Assert.Equal(RawValueKind.DWord, restored.Kind);
        Assert.Equal(42, restored.Number);
    }

    [Fact]
    public void 字符串值应能往返序列化()
    {
        var original = RawValue.FromString("含特殊字符 \"引号\" 和 换行");
        var restored = RawValue.FromJson(original.ToJson());

        Assert.Equal(RawValueKind.String, restored.Kind);
        Assert.Equal(original.Text, restored.Text);
    }

    [Fact]
    public void 损坏的Json应安全降级为missing()
    {
        Assert.Equal(RawValueKind.Missing, RawValue.FromJson("不是json").Kind);
        Assert.Equal(RawValueKind.Missing, RawValue.FromJson(null).Kind);
        Assert.Equal(RawValueKind.Missing, RawValue.FromJson("").Kind);
        Assert.Equal(RawValueKind.Missing, RawValue.FromJson("{\"invalid\":1}").Kind);
    }

    [Fact]
    public void 写入missing应删除值()
    {
        var store = new InMemoryUserValueStore();
        store.SetInt("Path", "Name", 5);
        Assert.Equal(5, store.GetInt("Path", "Name"));

        store.SetRaw("Path", "Name", RawValue.Missing);

        Assert.Null(store.GetInt("Path", "Name"));
    }

    [Fact]
    public void 内存存储应保留类型信息()
    {
        var store = new InMemoryUserValueStore();
        store.SetString("Path", "Text", "hello");
        store.SetInt("Path", "Number", 7);

        Assert.Equal(RawValueKind.String, store.GetRaw("Path", "Text").Kind);
        Assert.Equal(RawValueKind.DWord, store.GetRaw("Path", "Number").Kind);
        Assert.Equal("hello", store.GetString("Path", "Text"));
        Assert.Equal(7, store.GetInt("Path", "Number"));
    }
}