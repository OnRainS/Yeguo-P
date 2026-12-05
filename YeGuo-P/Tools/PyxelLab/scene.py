"""修改这个文件，就能用代码改变衣服和动画。坐标/颜色编号均为整数。"""
SIZE = (64, 64)
FRAME_COUNT = 8
DURATION_MS = 120
# 0 始终作为透明色；2/3/4 为衣服主色/阴影/高光。
PALETTE = [0x000000, 0x25334D, 0x4D8FD6, 0x3265A4,
           0x8AC8ED, 0xE9F3FC, 0xF2C66D, 0xFFFFFF,
           0x8996AA, 0x455568, 0xD97C82, 0xA55068,
           0x6FAF88, 0x3F785E, 0xAA8BC5, 0x74558F]


def render(frame, image):
    """在 Pyxel Image 上画一帧；无需窗口，预览与导出使用同一函数。"""
    image.cls(0)
    frame %= FRAME_COUNT
    bob = (0, -1, -1, 0, 0, 1, 1, 0)[frame]
    swing = (0, 1, 2, 2, 1, 0, -1, -1)[frame]
    y = 12 + bob
    # 帽兜：先画外轮廓，再填颜色。
    image.elli(22, y, 20, 20, 1)
    image.elli(24, y + 2, 16, 16, 3)
    image.elli(26, y + 4, 12, 12, 2)
    image.elli(28, y + 6, 8, 10, 1)
    # 两只袖子：整数位移，边缘不做模糊插值。
    for side in (-1, 1):
        sx = 14 if side == -1 else 41
        sy = y + 14 + side * swing
        image.tri(sx, sy, sx + 10, y + 12, sx + 8, y + 30, 1)
        image.rect(sx, sy + 5, 9, 15, 1)
        image.rect(sx + 1, sy + 5, 7, 14, 2)
        image.rect(sx + 1, sy + 17, 7, 3, 5)
        image.line(sx + 2, sy + 6, sx + 2, sy + 14, 4)
    # 衣身、下摆、拉绳和口袋。
    image.rect(22, y + 14, 20, 28, 1)
    image.rect(23, y + 15, 18, 26, 2)
    image.rect(37, y + 16, 4, 24, 3)
    image.line(24, y + 18, 24, y + 34, 4)
    image.rect(23, y + 38, 18, 3, 5)
    image.line(29, y + 16, 28, y + 24, 5)
    image.line(35, y + 16, 36, y + 24, 5)
    image.rectb(26, y + 29, 12, 6, 1)
    image.line(29, y + 29, 35, y + 29, 4)
    # 金色小徽章随帧闪烁，方便看出动画循环。
    image.pset(32, y + 22, 7 if frame % 2 else 6)
    image.line(30, y + 24, 34, y + 24, 6)
    image.line(32, y + 22, 32, y + 26, 6)
