namespace LifeForEasy.Core.Tweaks;

/// <summary>配置项作用域，决定是否需要提权。</summary>
public enum TweakScope
{
    /// <summary>当前用户，HKCU 范围，无需提权。</summary>
    CurrentUser = 0,

    /// <summary>所有用户，HKLM 范围，需要管理员权限。</summary>
    AllUsers = 1,
}