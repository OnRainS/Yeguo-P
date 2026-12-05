from pathlib import Path
p=Path("MainWindow.axaml");s=p.read_text("utf8")
old='''                  <Grid ColumnDefinitions="*,*" ColumnSpacing="8">
                    <Button Grid.Column="0" Content="打开专用模板" Height="36" CornerRadius="8" Click="ExportLibreSpriteTemplate_Click"/>
                    <Button Grid.Column="1" Content="打开 LibreSprite" Height="36" CornerRadius="8" Click="OpenLibreSprite_Click"/>
                  </Grid>'''
new='''                  <Button Content="1  打开模板并绘制" Height="40" CornerRadius="8"
                          Click="ExportLibreSpriteTemplate_Click"/>'''
assert old in s;s=s.replace(old,new)
old='''                  <Grid ColumnDefinitions="*,*" ColumnSpacing="8" RowDefinitions="Auto,Auto" RowSpacing="8">
                    <Button Grid.Row="0" Grid.Column="0" Height="36" CornerRadius="8" Content="导出成品 PNG" Click="ExportLibreSpriteClean_Click"/>
                    <Button Grid.Row="0" Grid.Column="1" Height="36" CornerRadius="8" Content="一键完成并试穿" Click="ExportAndTryOnLibreSprite_Click"/>
                    <Button Grid.Row="1" Grid.Column="0" Height="36" CornerRadius="8" Content="导入官方素材" Click="ImportLibreSpriteSheet_Click"/>
                    <Button Grid.Row="1" Grid.Column="1" Height="36" CornerRadius="8" Content="叠加预览" Click="PreviewLayeredHair_Click"/>
                  </Grid>'''
new='''                  <Button Height="40" CornerRadius="8" Content="2  完成并试穿（自动生成 PNG + ZIP）"
                          Click="ExportAndTryOnLibreSprite_Click"/>
                  <Expander Header="其他操作" IsExpanded="False">
                    <Grid ColumnDefinitions="*,*" RowDefinitions="Auto,Auto" ColumnSpacing="8" RowSpacing="8" Margin="0,8,0,0">
                      <Button Grid.Row="0" Grid.Column="0" Content="只导出 PNG" Height="36" CornerRadius="8"
                              Click="ExportLibreSpriteClean_Click"/>
                      <Button Grid.Row="0" Grid.Column="1" Content="导入官方素材" Height="36" CornerRadius="8"
                              Click="ImportLibreSpriteSheet_Click"/>
                      <Button Grid.Row="1" Grid.Column="0" Content="打开 LibreSprite" Height="36" CornerRadius="8"
                              Click="OpenLibreSprite_Click"/>
                      <Button Grid.Row="1" Grid.Column="1" Content="叠加预览" Height="36" CornerRadius="8"
                              Click="PreviewLayeredHair_Click"/>
                    </Grid>
                  </Expander>'''
assert old in s;s=s.replace(old,new)
p.write_text(s,"utf8")
print("studio reduced to two principal actions and optional advanced expander")
