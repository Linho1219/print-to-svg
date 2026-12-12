<img alt="图标" src="./App/Assets/icon.png" width="96" height="96" />

# Print to SVG

[English](README.md) | 简体中文

将任意软件中的可打印内容转换为 SVG！

基于 Print Support Virtual Printer，安装后进入系统打印机列表，任意应用（AutoCAD、Office…）打印即可输出 SVG。

界面在启动时跟随 Windows 显示语言。中文系统使用简体中文，其他语言使用英文。

**代码由 LLM 参与实现。**

![截图](screenshots/screenshot-zh.png)

## 安装

需要 Windows 11 24H2 或更高版本、x64 和 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0)。

1. 从 [项目 Releases](https://github.com/Linho1219/print-to-svg/releases) 下载 `.msix` 和 `PrintToSvg.cer`
2. 本软件是自签名软件，所以需要安装证书：双击 CER，选择 安装证书 → 本地计算机 → 将所有的证书都放入下列存储 → 受信任人（Trusted People），后续更新无需重复安装
3. 双击 MSIX 安装

安装后，其他软件的打印菜单中应出现【Print to SVG】项，选择此项打印即可唤出软件窗口执行处理。

## 构建和注册

需要 Windows 开发人员模式、.NET 10 SDK、Visual Studio C++ x64 工具链和 Windows SDK 10.0.26100.0，在仓库根目录用 PowerShell 7 构建。

```powershell
./build.ps1
dotnet out/package/PrintToSvg.dll --test
powershell.exe -NoProfile -Command 'Add-AppxPackage -Register (Resolve-Path out/package/AppxManifest.xml)'
Get-Printer -Name 'Print to SVG'
```

开发包将直接引用 `out/package`，使用期间需要保留该目录，卸载可直接从 Windows 设置的已安装应用中移除 Print to SVG。

## 测试和排查

- 打开作业、翻页、导出遇到异常时，弹窗会显示本地日志位置。打印启动的程序将日志写到包的 `LocalState\Logs`，直接启动时写到 `%LOCALAPPDATA%\PrintToSvg\Logs`
- 用 `dotnet out/package/PrintToSvg.dll --check sample.oxps` 可逐页转换并序列化到空输出流，也支持直接指定 `.oxps.active` 文件
- 应用以接收成功为打印任务完成点，关闭窗口会清理对应的临时作业。出现转换问题时，需在窗口关闭前从下列目录复制对应的 `.oxps.active` 文件，改名为 `.oxps` 后即可离线复现

```powershell
$family = (Get-AppxPackage Linho.PrintToSvg).PackageFamilyName
Get-ChildItem "$env:LOCALAPPDATA\Packages\$family\LocalState"
# 不经过打印队列，直接预览或执行转换测试，测试会写入样本旁的 .1.svg 等文件
./out/package/PrintToSvg.exe sample.oxps
dotnet out/package/PrintToSvg.dll --test sample.oxps
```
