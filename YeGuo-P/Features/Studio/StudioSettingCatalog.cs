using System;
namespace YeGuo.UI.Prototype;
internal sealed record StudioSetting(string Id,string Label,string Group,int Min,int Max,string[]? Choices,int[] Values);
internal static class StudioSettingCatalog
{
    internal static readonly StudioSetting[] All = {
        new("brush-pattern","图像笔刷对齐","笔刷",0,2,new string[] {"对齐源图","对齐目标","普通笔刷"},new int[] {0,1,2}),
        new("brush-shape","笔刷形状","笔刷",0,2,new string[] {"圆形","方形","线形"},new int[] {0,1,2}),
        new("brush-angle","笔刷角度","笔刷",0,180,null,new int[] {}),
        new("ink","绘画模式","笔刷",0,4,new string[] {"简单","透明度混合","复制颜色与透明度","锁定透明像素","色阶明暗"},new int[] {0,1,2,3,4}),
        new("filled","封闭填充","笔刷",0,1,new string[] {},new int[] {}),
        new("filled-preview","填充预览","笔刷",0,1,new string[] {},new int[] {}),
        new("spray-width","喷洒宽度","喷枪",1,128,null,new int[] {}),
        new("spray-speed","喷洒速度","喷枪",1,100,null,new int[] {}),
        new("fill-reference","填色参考","填色",0,1,new string[] {"当前图层","全部可见图层"},new int[] {0,1}),
        new("fill-grid","遇到网格停止","填色",0,2,new string[] {"不停","网格可见时","始终"},new int[] {0,1,2}),
        new("eye-sample","吸色图层","吸色",0,1,new string[] {"全部图层","当前图层"},new int[] {0,1}),
        new("eye-channel","吸色通道","吸色",0,9,new string[] {"颜色与透明度","颜色","透明度","RGBA","RGB","HSVA","HSV","灰度与透明度","灰度","索引"},new int[] {0,1,2,3,4,5,6,7,8,9}),
        new("auto-layer","自动选中图层","移动",0,1,new string[] {},new int[] {}),
        new("selection-mode","选区模式","选区",0,2,new string[] {"新建","添加","减去"},new int[] {0,1,2}),
        new("selection-opaque","选区不透明","选区",0,1,new string[] {},new int[] {}),
        new("selection-auto-opaque","自动不透明","选区",0,1,new string[] {},new int[] {}),
        new("pivot-visible","显示变换轴心","选区",0,1,new string[] {},new int[] {}),
        new("pivot-position","变换轴心","选区",0,8,new string[] {"左上","上","右上","左","中心","右","左下","下","右下"},new int[] {0,1,2,3,4,5,6,7,8}),
        new("symmetry-enabled","启用对称","对称作画",0,1,new string[] {},new int[] {}),
        new("symmetry-mode","对称模式","对称作画",0,32,new string[] {"关闭","左右镜像","上下镜像","双轴镜像","45° 对角","135° 对角","双对角","旋转180°","旋转90°"},new int[] {0,1,2,3,4,8,12,16,32}),
        new("symmetry-x","竖轴 X（像素）","对称作画",0,4096,null,new int[] {}),
        new("symmetry-y","横轴 Y（像素）","对称作画",0,4096,null,new int[] {}),
        new("onion-prev","前面几帧","动画残影",0,64,null,new int[] {}),
        new("onion-next","后面几帧","动画残影",0,64,null,new int[] {}),
        new("onion-opacity","残影不透明度","动画残影",0,255,null,new int[] {}),
        new("onion-step","逐帧透明衰减","动画残影",0,255,null,new int[] {}),
        new("onion-type","残影颜色","动画残影",0,1,new string[] {"原色","前红后蓝"},new int[] {0,1}),
        new("onion-layer","仅当前图层","动画残影",0,1,new string[] {},new int[] {}),
        new("onion-loop","按动画标签循环","动画残影",0,1,new string[] {},new int[] {}),
        new("onion-position","残影叠放","动画残影",0,1,new string[] {"画面后面","画面前面"},new int[] {0,1}),
        new("grid-visible","显示普通网格","网格与平铺",0,1,new string[] {},new int[] {}),
        new("grid-snap","吸附普通网格","网格与平铺",0,1,new string[] {},new int[] {}),
        new("grid-opacity","网格不透明度","网格与平铺",0,255,null,new int[] {}),
        new("pixel-grid-opacity","像素网格透明度","网格与平铺",0,255,null,new int[] {}),
        new("pixel-grid-auto","网格随缩放淡出","网格与平铺",0,1,new string[] {},new int[] {}),
        new("tiled","平铺预览","网格与平铺",0,3,new string[] {"关闭","水平","垂直","双向"},new int[] {0,1,2,3}),
        new("background-size","透明棋盘大小","网格与平铺",0,3,new string[] {"16 像素","8 像素","4 像素","2 像素"},new int[] {0,1,2,3}),
        new("background-zoom","棋盘跟随缩放","网格与平铺",0,1,new string[] {},new int[] {}),
        new("right-click","画布右键","画布操作",0,3,new string[] {"背景色绘画","吸取前景色","橡皮","平移"},new int[] {0,1,2,3}),
        new("rewind-stop","停止回到首帧","播放",0,1,new string[] {},new int[] {}),
        new("play-once","只播放一次","播放",0,1,new string[] {},new int[] {}),
        new("grid-x","网格起点 X","网格与平铺",0,4096,null,new int[] {}),
        new("grid-y","网格起点 Y","网格与平铺",0,4096,null,new int[] {}),
        new("grid-w","网格宽度","网格与平铺",1,4096,null,new int[] {}),
        new("grid-h","网格高度","网格与平铺",1,4096,null,new int[] {}),
    };
    internal static bool Visible(string group,string tool) => group switch {
        "笔刷" => tool is "pencil" or "eraser" or "spray" or "line" or "curve" or "rectangle" or "ellipse" or "contour" or "polygon" or "filled_rectangle" or "filled_ellipse" or "blur" or "jumble",
        "喷枪" => tool=="spray", "填色" => tool is "paint_bucket" or "magic_wand", "吸色" => tool=="eyedropper", "移动" => tool=="move",
        "选区" => tool is "rectangular_marquee" or "elliptical_marquee" or "lasso" or "polygonal_lasso" or "magic_wand" or "move", _ => true
    };
    internal static bool Visible(StudioSetting spec,string tool) => spec.Id switch {
        "filled" or "filled-preview" => tool is "rectangle" or "ellipse",
        _ => Visible(spec.Group,tool)
    };
}
