namespace PCLCS;
public static class Configs {

    public static readonly ConfigEntry<string> DeveloperKey = new("DeveloperKey", "");

    public static readonly DynamicConfigEntry<McInstallManifest> McInstallManifest = new("MinecraftInstallManifest", null);

    // Java

    /// <summary> 当前 Java 相关配置的版本。0 代表尚未从老的 Settings 系统中迁移。</summary>
    public static readonly ConfigEntry<int> JavaConfigVersion = new("JavaConfigVersion", 0);
    public static readonly ConfigEntry<ConcurrentList<Java>> JavaList = new("JavaList", []);
    public static readonly ConfigEntry<List<string>> JavaRemovedList = new("JavaRemovedList", []);
    public static readonly DynamicConfigEntry<bool> JavaMigrated = new("InstanceMigratedJava", false);
    public static readonly DynamicConfigEntry<Java> JavaForced = new("InstanceForcedJava", null);

    // GTNH

    /// <summary>安装过 GTNH 后永久保留统计入口；作为普通启动器配置保存在 AppData 的 config.json。</summary>
    public static readonly ConfigEntry<bool> GtnhStatisticsActivated = new("GtnhStatisticsActivated", false);

    // 启动器成就：稳定 ID → 首次解锁时间（Unix 秒），不随游戏版本、登录账号切换。
    public static readonly ConfigEntry<Dictionary<string, long>> AchievementUnlocks = new("AchievementUnlocks", []);

    // 提示

    public static readonly ConfigEntry<bool> HintModifyInstanceWarning = new("HintModifyInstanceWarning", false);

    static Configs() {
        /// 当 JavaForced 获取到一个不在 JavaList 中的值时，将其重置为 null。
        JavaForced.PreviewGet += (args, provider) => {
            if (args.Value is not null && !JavaList.Get()!.Contains(args.Value)) {
                args.Value = null;
                JavaForced.Reset(provider);
            }
        };
    }
}
