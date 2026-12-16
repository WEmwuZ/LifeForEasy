using Xunit;

namespace LifeForEasy.Tests;

/// <summary>
/// SQLite 相关测试的集合定义。并发访问同一类临时文件容易互相干扰，
/// 因此显式串行执行。
/// </summary>
[CollectionDefinition("Sqlite", DisableParallelization = true)]
public sealed class SqliteCollection
{
}