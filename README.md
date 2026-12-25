# AirPort（Windows + Android）

AirPort 是一款免费的 Clash 节点客户端，提供 Windows 端与 Android 端。程序自动从公开订阅源抓取节点，经过解析去重、端口预筛、真实握手测延迟与下载测速后，仅保留实测可用的节点，生成可直接导入 Clash 客户端的订阅链接，并提供本地代理与自动切换能力。

## Windows 端

程序自动从公开订阅源抓取节点，经过解析去重、端口预筛、真实握手测延迟与下载测速后，仅保留实测可用的节点，生成可直接导入 Clash 客户端的订阅链接，并提供本地代理与自动切换能力。

## 功能

- 多源抓取：内置 13 个公开 Clash 订阅源，可用源不足时自动补充其他公开源。
- 并发测速：多线程并发完成抓取与测速，切换界面不中断任务，界面实时显示每个节点的测速状态与结果，失效节点以红色标记。
- 真实吞吐筛选：不只依赖延迟，同时进行真实下载测速，只输出实测可用的节点。
- 地区分类：节点按地区/国家归类，选择国家即自动切换到该分类下最快节点，首页显示当前节点的国家与地理位置。
- 订阅输出：每次抓取后生成订阅链接，可一键复制后导入手机或其他设备上的 Clash 客户端；配置按国内直连、境外走代理分流。
- 本地代理与守护：启动代理后持续监测节点连通性与速度，出现掉速或失败率过高时自动拉取新节点并切换到最快节点；筛选结果超过 12 小时自动后台重筛。
- 界面：Clash 风格，启用/停止合并为单一主按钮，拉取与测速独立成栏。

## 目录结构

```
src/Core.cs        抓取、解析、测速、节点管理核心
src/Clash.cs       Clash 内核（verge-mihomo）交互与配置生成
src/SubServer.cs   本地订阅服务
src/Settings.cs    设置持久化
src/Home.cs        首页
src/Ui.cs          自绘界面控件与主窗口
src/Program.cs     程序入口与主流程
src/urls.txt       默认订阅源列表
build.ps1          编译脚本
app.ico            应用图标
```

## 编译

无需 Visual Studio，使用系统自带的 .NET Framework 编译器：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

输出 `AirPort.exe`。运行时依赖 `%LOCALAPPDATA%` 下的数据目录与 Clash 内核可执行文件。

## 安卓端

安卓端源码位于 `android/`，包名 `com.airport.client`，内置 mihomo 内核，可直接在手机端完成抓取、测速、节点管理与本地代理，无需另装 Clash 客户端。

- 抓取与测速流程与 Windows 端一致：并发抓取、端口预筛、真实握手测速，失效节点红色标记，获取完成后显示本次耗时。
- 规则模式支持规则分流、全局代理（全部走代理）与直连。
- 节点按国家/地区分类，选择地区后自动切换到该分类下最快节点。
- 安装包见 Releases 页面。

编译需 Android SDK 的 build-tools 与 platform，执行：

```bash
cd android
./build.sh
```

## 运行数据

数据目录为 `%LOCALAPPDATA%\NodePilot\`，包含 Clash 配置、节点缓存、订阅配置与运行日志。

## 说明

本项目为个人自用工具，节点均来自公开订阅源，可用性由源站与网络环境决定。
