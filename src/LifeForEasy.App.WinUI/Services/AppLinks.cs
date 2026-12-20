namespace LifeForEasy.App.WinUI.Services;

/// <summary>
/// 应用内使用的公网链接与联系信息常量，统一维护避免各页面各自硬编码。
/// </summary>
public static class AppLinks
{
    /// <summary>公网隐私政策地址（GitHub Pages）。</summary>
    public const string PrivacyPolicyUrl = "https://wemwuz.github.io/LifeForEasy/privacy.html";

    /// <summary>公网隐私政策中的第三方组件与许可声明章节。</summary>
    public const string ThirdPartyNoticesUrl = PrivacyPolicyUrl + "#zh-s11";

    /// <summary>对外联系邮箱。</summary>
    public const string ContactEmail = "lfe_main_01@outlook.com";

    /// <summary>邮件链接。</summary>
    public const string ContactEmailUri = "mailto:" + ContactEmail;
}
