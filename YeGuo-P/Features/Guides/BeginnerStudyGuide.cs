using System;
using System.Collections.Generic;

namespace YeGuo.UI.Prototype;

/// <summary>
/// Beginner-facing learning sequence. The lesson text is deliberately independent
/// from UI so the same official-coordinate rules can be tested and documented.
/// A complete character is a ten-slot outfit, not a single flattened PNG.
/// </summary>
internal static class BeginnerStudyGuide
{
    internal sealed record PartLesson(string Name, string Large, string Small,
        string Motion, string Pitfall);

    internal sealed record Lesson(int Index, string Title, string Body, string Task,
        string Tip);

    public const int StageCount = 8;

    private static readonly IReadOnlyDictionary<string, PartLesson> PartLessons =
        new Dictionary<string, PartLesson>(StringComparer.Ordinal)
        {
            ["cset"] = new("套装", "先绘制大人物整体服装（100×150）。只画服装，不要描入人物皮肤与脸。",
                "普通套装有正、背身体、手臂、腿部六张小人物基础图；加上大图共七个绘制层。",
                "套装身体为静态锚点；手臂15+9、腿12格的正/背动作姿态由程序生成初稿，复杂裙摆必须手动核对。",
                "套装与上衣、裤装、外套互斥；特殊套装如独立头、翅膀等，需要高级制作。"),
            ["hair"] = new("发型", "绘制大人物后发、前发。先画遮在头后面的发丝，再画额前刘海。",
                "绘制小人物正面发型与背面发型（40×60）；方向、镜像和头部遮挡都要检查。",
                "普通发型只需要方向图，无需手臂、腿部动作帧；动态发型另外处理。",
                "后发必须在头部后面；参考头模只负责对齐，绝不能导入服装 PNG。"),
            ["clot"] = new("上衣", "绘制大人物衣身与袖子（100×150）；让领口、肩部与底模对齐。",
                "画小人物正面和背面衣身（40×60）。长款可选画正背下摆层，普通短上衣不必画。",
                "上衣会使用 H5 小人物手臂动作姿态；自动几何补帧只是草稿，特别要检查抬手和弯肘。",
                "上衣是透明覆盖层；原人物身体是否显示应由服装配置 displaytemplate 决定。"),
            ["pant"] = new("裤装", "先画大人物裤子或裙子的主体预览，保留脚踝和腰线位置。",
                "画小人物正面和背面裤腿（40×60），两方向不可简单复制。",
                "正、背腿部各有12个常见动作姿态；可以自动生成初稿，但要确认迈步时裤脚不穿帮。",
                "不要把参考腿部皮肤烘焙进裤装；长裙要注意图层覆盖。"),
            ["coat"] = new("外套", "画大人物外套轮廓：衣领、肩线、袖子及外层下摆。",
                "画小人物正面和背面外套；长外套可选择正、背下摆图层。",
                "与上衣类似，手臂动作格可以自动补齐；宽袖、斗篷及飘带需要逐帧校正。",
                "外套的前后遮挡关系与上衣不同，不能把所有层都挪到人物前面。"),
            ["hats"] = new("帽子", "画大人物帽子，沿底模头顶对齐，不要把头发和头部重新绘入。",
                "画小人物正面、背面帽子；检查帽檐遮挡。",
                "普通帽子只需方向素材，不需要手脚动作序列。",
                "帽子与发型的叠放需符合原 H5；不要将参考层合并。"),
            ["bear"] = new("胡须", "画大人物鼻下、嘴边或下巴的胡须，保留原表情。",
                "画小人物正面、背面胡须；缩小后辨认轮廓。",
                "普通胡须没有手脚动作姿态序列。",
                "按游戏性别与服饰互斥规则试穿，不能硬烘焙底模。"),
            ["glas"] = new("眼镜", "画大人物镜框与镜片，留出眼睛显示区域。",
                "画小人物正面和背面镜框，检查左右侧与透明度。",
                "普通眼镜是静态方向图；特殊眨眼等 _Animate 时间动画需单独的帧资源。",
                "镜片应该透明；不能把眼睛表情和脸一并覆盖。"),
            ["mask"] = new("面饰", "画大人物面部局部贴饰，确认它实际覆盖眼睛、嘴或脸颊的哪一部分。",
                "画小人物正面与背面面饰，只保留需要的遮挡。",
                "普通面饰多为静态方向图；动态粒子另需读取原始动画符号。",
                "不能假定所有面饰都放在脸最前层，按官方渲染层级检查。"),
            ["wing"] = new("翅膀", "画大人物背部装饰预览；注意翅根固定在肩背。",
                "画小人物正面与背面翅膀，区分人物背后的部分和前景装饰。",
                "普通翅膀可以是静态方向图；扇动、发光或粒子可能拥有独立动画符号。",
                "翅膀前景、背景以及特殊动画不能简单压成同一层。")
        };

    public static string[] RecommendedCharacterOrder =>
        new[] { "hair", "clot", "pant", "coat", "hats", "glas", "mask", "wing" };

    public static string PartName(string part) =>
        PartLessons.TryGetValue(part, out var info) ? info.Name : "服装";

    public static Lesson Get(string part, int index)
    {
        if (!PartLessons.TryGetValue(part, out var info))
            throw new ArgumentException("不支持的部件类型。", nameof(part));
        if (index < 0 || index >= StageCount)
            throw new ArgumentOutOfRangeException(nameof(index));

        return index switch
        {
            0 => new(index, "认识完整人物",
                "皮卡堂的完整角色 = 官方人物底模 + 表情 + 最多十个服饰槽位。你制作的是透明的服饰部件，不必重画人体。一个「套装」可以覆盖身体，但不能代替全部十槽位。",
                "先确定想做的角色：颜色、发型、衣服、裤装和可选装饰；在纸上或简单草图上规划配色。",
                "初学顺序：发型 → 上衣 → 裤装 → 可选外套 / 帽子 / 眼镜等；表情可以先使用游戏自带样式。"),
            1 => new(index, "确定素材类别和性别",
                $"当前选择：{info.Name}。先分清它是独立服饰还是套装，然后选择男 / 女模板。两性可分别制作；不要直接把某一性别的底模强行通用。",
                "在上方选择部位和性别，准备一个简洁的颜色方案，下一步打开教程工程。",
                info.Pitfall),
            2 => new(index, "认识画布、图层与工具",
                "按「打开模板并绘制」进入 LibreSprite。左边是调色板，中间是像素画布，下面是图层。可以放大检查，但使用铅笔逐像素画，不用模糊笔刷。",
                "先认识：绘制_ 图层可以画；参考_ 图层和「教程_绘制范围」只做对齐参考。教程层是锁定的，不参与导出。",
                "LibreSprite 基本操作：铅笔画点、橡皮擦、鼠标滚轮放大画布、撤销 Ctrl+Z、保存 Ctrl+S。先确认选中了正确的绘制层。"),
            3 => new(index, $"画好{info.Name}的大人物",
                info.Large + " 大人物区尺寸是100×150；图片不是让你画整个人，而是让你画这个部件在人物身上的效果。",
                "先用少量颜色画外轮廓，再填主要颜色，最后补阴影。保存 .ase 工程；不要压平图层。",
                "可以先制作最简单的纯色版本，重点验证位置与遮挡；复杂纹理应该留到初稿试穿后再添加。"),
            4 => new(index, "补齐小人物正面和背面",
                info.Small + " 小人物与大人物使用不同的画布比例，不能直接把大图缩小充数。",
                "分别切换正、背绘制层，先画轮廓与主要色块，再检查帽子、领口、肩膀、腰部或脚踝位置。",
                "正面和背面的衣服花纹、头发及布料遮挡往往不同。不要为了省事复制一张。"),
            5 => new(index, "理解动作与图层遮挡",
                info.Motion,
                "完成静止姿态后，查看前后分层和透明度。上衣、套装、裤装应在导出后检查动作姿态条带。",
                "40×60 的连续格子通常是动作姿态，不等于会自动循环播放的时间动画；_Animate 动画是另一套资源。"),
            6 => new(index, "生成官方尺寸图集并检查",
                "YeGuo 会从多图层工程输出 700×840 PNG 和 H5 样式资源包。自动检查尺寸、必要区域与透明度只是第一关，并不能自动判断艺术质量。",
                "先输入服饰名称，再点击「完成并试穿」。有缺少的区域就回 LibreSprite 补画并保存；有动作失真就打开「其他操作 → 校正生成的动作姿态」。",
                "参考底模、教程标记、棋盘背景都不能进入成品 PNG。官方 ZIP 的 data.json、library.json 与 symbols/ 是资源结构，单张 PNG 不等于全部官方内容。"),
            7 => new(index, "试穿并组成完整人物",
                "在「自制服装」里试穿制作好的部件。检查大人物、四方向小人物和动作；再制作其他部件。最终将各个部件穿到角色身上并保存到「我的衣柜」。",
                "查看角色是否缺少皮肤、身体、手脚、发型或装饰；确认保存的是十槽位搭配，而不是把角色压成一张静态图。",
                "套装会与上衣、裤装、外套互斥。官方服务器是否接受自制素材与 YeGuo 本地试穿是两件不同的事。"),
            _ => throw new InvalidOperationException()
        };
    }
}
