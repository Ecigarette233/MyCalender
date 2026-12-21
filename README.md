# MyCalender

免费开源的 Windows 半透明桌面日历。支持月视图、周视图、任务模板、便签和目标倒数日。

[下载最新安装包](https://github.com/Ecigarette233/MyCalender/releases/latest/download/MyCalender-Setup-x64.exe) · [版本记录与 SHA-256 校验值](https://github.com/Ecigarette233/MyCalender/releases) · [开发说明](CONTRIBUTING.md)

![MyCalender 月视图](docs/calendar.png)

## 开始使用

适用于 Windows x64，需要 .NET Framework 4.8 或更高版本。安装包未签名。首次安装时，程序和数据各选一个独立的可写文件夹。

- **任务**　双击日期编辑，回车换行，Ctrl+Enter 保存。拖动改期，右键标记完成或设置倒数日。
- **批量添加**　点击便签左侧的列表加号，选择普通添加或[自定义模板](docs/batch.png)。可从表格粘贴多行，Ctrl+Z 整批撤销。
- **周次**　在[日历设置](docs/settings.png)中设置教学周起止日期。截止日所在周仍计入，截止日可留空。自然周独立显示。
- **桌面卡片**　便签和[倒数日](docs/countdown.png)可分别置顶、锁定或隐藏。拖动倒数日边缘可调整大小，右键可恢复默认尺寸。拖动卡片时按住 Shift 可暂停自动对齐。
- **提醒**　填写时间并选择提前量。请保持程序运行、允许 Windows 通知。隐藏日历内容时暂停提醒。

## 更新与备份

v1.1 用户请先导出存档，从托盘退出，运行新版安装包并选择原程序目录。安装器会沿用原数据目录。

从 v1.2 安装版开始，发现新版本后点「立即更新」，程序会下载、校验并重启。也可在「日历设置 → 关于」手动检查或关闭启动检查。

通过菜单「导出存档」带走任务、便签、模板、倒数日和日期底色。在新电脑上用同版或新版导入，确认后会替换当前内容。存档为明文，请妥善保管。v1.2 可读取旧存档，保存后旧版无法读取。

卸载前从托盘退出，运行程序目录里的 `Uninstall.exe`。默认保留本地数据。

[MIT 许可](LICENSE) · [中国大陆节假日数据](https://github.com/NateScarlet/holiday-cn)（[许可](src/Assets/Holidays/LICENSE)）
