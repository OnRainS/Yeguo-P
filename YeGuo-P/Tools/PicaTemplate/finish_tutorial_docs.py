from pathlib import Path
p=Path("Tools/PicaTemplate/make_tutorial_pack.py");s=p.read_text("utf8")
s=s.replace('''第4/6/11/13行常为空，但特殊素材可能使用，不能一律删除。''',
'''第4/6/11/13行常为空，但特殊素材可能使用，不能一律删除。长款上衣/外套可使用可选下摆层写入第5/12行。''')
p.write_text(s,"utf8")
p=Path("README.md");s=p.read_text("utf8")
s=s.replace('''- 默认普通套装 7 个绘制层；上衣/外套、裤装、套装的动作姿态补帧为几何初稿，需要按教程逐帧校正。教程模板和本地图集符合检查，不代表官方服务器接受自制资源。''',
'''- 默认普通套装 7 个绘制层；上衣/外套额外提供可选的正背下摆层，长款裙摆/鱼尾可以映射到第5/12行腿部姿态带。上衣/外套、裤装、套装的动作姿态补帧为几何初稿，需要按教程逐帧校正。教程模板和本地图集符合检查，不代表官方服务器接受自制资源。''')
p.write_text(s,"utf8")
p=Path("DEVELOPMENT_HANDOFF.md");s=p.read_text("utf8")
s += '''
- 长款服装补充：clot/coat 模板新增可选的正、背下摆绘制层，映射到 y=300 与 y=720 的腿部姿态带。仅当下摆层确实有像素时才为 clot/coat 补齐这两条 12 格序列；不会强制给普通短上衣生成腿部图。端到端 LibreSprite 测试已扩展到手臂 4 条与腿部 2 条姿态带。
'''
p.write_text(s,"utf8")
print("tutorial docs and handoff updated for long hems")
