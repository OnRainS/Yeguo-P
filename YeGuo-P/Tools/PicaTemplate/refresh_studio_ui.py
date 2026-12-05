from pathlib import Path
p=Path("MainWindow.axaml")
s=p.read_text("utf8")
a=s.index('        <Border x:Name="StudioPanel"')
b=s.index('        <Border x:Name="CatalogPanel"',a)
new='''        <Border x:Name="StudioPanel" Grid.Column="0" Background="#FFFFFF" CornerRadius="12" IsVisible="False" ClipToBounds="True">
            <Grid RowDefinitions="Auto,Auto,Auto,*" RowSpacing="16" Margin="16">
              <Grid ColumnDefinitions="*,Auto" ColumnSpacing="8">
                <StackPanel Spacing="4">
                  <TextBlock Text="素材制作" FontSize="16" FontWeight="SemiBold"/>
                  <TextBlock Text="按部位绘制 · 官方格式转换" FontSize="11" Foreground="#64748B"/>
                </StackPanel>
                <Button Grid.Column="1" Content="返回服装" Click="AllNav_Click" Padding="16,8"/>
              </Grid>
              <Border Grid.Row="1" Background="#F7F8FA" CornerRadius="12" Padding="16">
                <StackPanel Spacing="12">
                  <TextBlock Text="选择素材" FontSize="13" FontWeight="SemiBold"/>
                  <Grid ColumnDefinitions="*,Auto" ColumnSpacing="8">
                    <ComboBox x:Name="ExternalEditorPart" Grid.Column="0" HorizontalAlignment="Stretch" SelectedIndex="1">
                      <ComboBoxItem Content="套装"/><ComboBoxItem Content="发型"/><ComboBoxItem Content="上衣"/>
                      <ComboBoxItem Content="裤装"/><ComboBoxItem Content="外套"/><ComboBoxItem Content="帽子"/>
                      <ComboBoxItem Content="胡须"/><ComboBoxItem Content="眼镜"/><ComboBoxItem Content="面饰"/>
                      <ComboBoxItem Content="翅膀"/>
                    </ComboBox>
                    <ComboBox x:Name="ExternalEditorSex" Grid.Column="1" Width="104" SelectedIndex="0">
                      <ComboBoxItem Content="跟随角色"/><ComboBoxItem Content="男"/><ComboBoxItem Content="女"/>
                    </ComboBox>
                  </Grid>
                  <Grid ColumnDefinitions="*,*" ColumnSpacing="8">
                    <Button Grid.Column="0" Content="打开专用模板" Height="36" CornerRadius="8" Click="ExportLibreSpriteTemplate_Click"/>
                    <Button Grid.Column="1" Content="打开 LibreSprite" Height="36" CornerRadius="8" Click="OpenLibreSprite_Click"/>
                  </Grid>
                  <TextBlock Text="模板参考层不会导出。发型只绘制前发、后发及小人物两个方向。" FontSize="11" Foreground="#64748B" TextWrapping="Wrap"/>
                </StackPanel>
              </Border>
              <Border Grid.Row="2" Background="#F7F8FA" CornerRadius="12" Padding="16">
                <StackPanel Spacing="12">
                  <TextBlock Text="转换与试穿" FontSize="13" FontWeight="SemiBold"/>
                  <TextBox x:Name="ExternalEditorName" Watermark="服装名称（保存到自制服装时填写）"/>
                  <Grid ColumnDefinitions="*,*" ColumnSpacing="8" RowDefinitions="Auto,Auto" RowSpacing="8">
                    <Button Grid.Row="0" Grid.Column="0" Height="36" CornerRadius="8" Content="导出成品 PNG" Click="ExportLibreSpriteClean_Click"/>
                    <Button Grid.Row="0" Grid.Column="1" Height="36" CornerRadius="8" Content="导出并试穿" Click="ExportAndTryOnLibreSprite_Click"/>
                    <Button Grid.Row="1" Grid.Column="0" Height="36" CornerRadius="8" Content="导入官方素材" Click="ImportLibreSpriteSheet_Click"/>
                    <Button Grid.Row="1" Grid.Column="1" Height="36" CornerRadius="8" Content="叠加预览" Click="PreviewLayeredHair_Click"/>
                  </Grid>
                  <TextBlock x:Name="LibreSpriteStatus" Text="选择部位，打开模板开始绘制。" FontSize="11" Foreground="#64748B" TextWrapping="Wrap"/>
                  <TextBlock Text="目前发型支持专用图集转换；其他部位的专用图集映射仍在完善。" FontSize="11" Foreground="#64748B" TextWrapping="Wrap"/>
                </StackPanel>
              </Border>
              <StackPanel Grid.Row="3" HorizontalAlignment="Center" VerticalAlignment="Center" Spacing="8">
                <TextBlock Text="绘制 → 转换 → 试穿" FontSize="16" FontWeight="SemiBold" HorizontalAlignment="Center"/>
                <TextBlock Text="模板可随时重新打开，原有绘制工程不会被覆盖。" Foreground="#64748B" FontSize="12" HorizontalAlignment="Center"/>
              </StackPanel>
            </Grid>
          </Border>
'''
# Avalonia TextBox uses Watermark? existing PlaceholderText, keep compatibility.
new=new.replace('Watermark="服装名称（保存到自制服装时填写）"','PlaceholderText="服装名称（保存到自制服装时填写）"')
p.write_text(s[:a]+new+s[b:],"utf8")
print("studio layout rewritten")
