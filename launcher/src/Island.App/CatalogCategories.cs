using BlockDock.Core;

namespace Island.App;

internal static class CatalogCategories
{
    internal static readonly CatalogCategory All = new("全部类型");

    // PCL's category families mapped to the two providers' Minecraft search categories.
    internal static readonly IReadOnlyList<CatalogCategory> Packs = Array.AsReadOnly<CatalogCategory>([
        new("多人", 4484, "multiplayer"), new("性能优化", ModrinthSlug: "optimization"),
        new("硬核", 4479, "challenging"), new("战斗", 4483, "combat"), new("任务", 4478, "quests"),
        new("科技", 4472, "technology"), new("魔法", 4473, "magic"), new("冒险", 4475, "adventure"),
        new("综合向", ModrinthSlug: "kitchen-sink"), new("探索", 4476), new("小游戏", 4477),
        new("科幻", 4474), new("空岛", 4736), new("原版改良", 5128), new("FTB", 4487),
        new("基于地图", 4480), new("轻量整合", 4481, "lightweight"), new("大型整合", 4482)
    ]);

    internal static readonly IReadOnlyList<CatalogCategory> Mods = Array.AsReadOnly<CatalogCategory>([
        new("世界生成", 406, "worldgen"), new("生物群系", 407), new("维度", 410), new("矿物与资源", 408), new("自然结构", 409),
        new("科技", 412, "technology"), new("管道与物流", 415), new("自动化", 4843), new("能源", 417), new("红石", 4558),
        new("食物与烹饪", 436, "food"), new("农业", 416), new("游戏机制", ModrinthSlug: "game-mechanics"),
        new("运输", 414, "transportation"), new("仓储", 420, "storage"), new("魔法", 419, "magic"),
        new("冒险", 422, "adventure"), new("装饰", 424, "decoration"), new("生物", 411, "mobs"), new("实用工具", 5191, "utility"),
        new("装备与工具", 434, "equipment"), new("创造模式", 9026), new("性能优化", 6814, "optimization"),
        new("信息显示", 423), new("服务器", 435, "social"), new("支持库", 421, "library")
    ]);
}
