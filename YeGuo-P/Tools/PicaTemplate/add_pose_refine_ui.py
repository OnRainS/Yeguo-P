from pathlib import Path
p=Path("MainWindow.axaml");s=p.read_text("utf8")
needle='''<Grid ColumnDefinitions="*,*" RowDefinitions="Auto,Auto" ColumnSpacing="8" RowSpacing="8" Margin="0,8,0,0">'''
assert needle in s;s=s.replace(needle,'''<Grid ColumnDefinitions="*,*" RowDefinitions="Auto,Auto,Auto" ColumnSpacing="8" RowSpacing="8" Margin="0,8,0,0">''',1)
needle='''                      <Button Grid.Row="1" Grid.Column="1" Content="叠加预览" Height="36" CornerRadius="8"
                              Click="PreviewLayeredHair_Click"/>
                    </Grid>'''
assert needle in s
s=s.replace(needle,'''                      <Button Grid.Row="1" Grid.Column="1" Content="叠加预览" Height="36" CornerRadius="8"
                              Click="PreviewLayeredHair_Click"/>
                      <Button Grid.Row="2" Grid.ColumnSpan="2" Content="校正生成的动作姿态" Height="36" CornerRadius="8"
                              Click="RefineActionPoses_Click"/>
                    </Grid>''')
p.write_text(s,"utf8")
p=Path("LibreSpriteExchange.cs");s=p.read_text("utf8")
needle='''    private void OpenLibreSprite_Click(object? sender, RoutedEventArgs e)
    {'''
assert needle in s
method='''    private void RefineActionPoses_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_lastTemplate == null)
            {
                LibreSpriteStatus.Text = "请先打开专用模板并完成至少一次图集导出。";
                return;
            }
            string atlas = Path.Combine(WorkshopDirectory,
                Path.GetFileNameWithoutExtension(_lastTemplate) + "_clean.png");
            if (!File.Exists(atlas))
            {
                LibreSpriteStatus.Text = "找不到已生成的图集，请先点击「完成并试穿」或「只导出 PNG」。";
                return;
            }
            // The 700x840 atlas contains every automatically expanded action pose.
            // Users may refine any pose manually without touching their compact ASE project.
            OpenLibreSpriteOrFolder(atlas);
            LibreSpriteStatus.Text = "已打开完整动作图集。修改后请另存为 PNG，使用「导入官方素材」导入校正版。" +
                Environment.NewLine + "原 240×250 绘制模板不会被覆盖。";
        }
        catch (Exception ex) { LibreSpriteStatus.Text = "动作姿态校正失败：" + ex.Message; }
    }

'''
s=s.replace(needle,method+needle)
p.write_text(s,"utf8")
print("added advanced action-frame refinement opening full atlas")
