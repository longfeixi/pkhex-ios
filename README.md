# PKHeX iOS（MVP）

把 PC 版 [PKHeX](https://github.com/kwsch/PKHeX)（宝可梦存档编辑器，C#）移植到 iOS 的第一版。
界面用 .NET MAUI 重写（触控友好、中文），存档解析/编辑核心直接复用官方的
**PKHeX.Core** NuGet 包（26.12.2，net10.0），所以支持的存档格式与 PC 版一致。

## 功能（MVP）

- 导入存档：文件选择器，或从其他 App 分享 /「用 PKHeX iOS 打开」
- 显示训练家名、游戏版本、游玩时间
- 浏览队伍与全部盒子（中文种族名、等级、昵称、闪光标记）
- 编辑宝可梦：昵称、等级、性格、能力修正性格（8 世代起）、特性、
  个体值 IV、努力值 EV、4 个招式（填中文名或 ID）
- 合法性检查（通过 / 未通过及问题数量）
- 导出修改后的存档（分享面板，保留原文件名）
- 导入时自动在 App 内保存一份原始存档备份

## 怎么得到 IPA

本仓库不包含 IPA。IPA 由 GitHub Actions 在 macOS 机器上自动打包
（iOS 构建必须用 Mac 上的 Xcode，Linux/Windows 本机无法完成）：

1. 把本仓库推到 GitHub（公开或私有均可）
2. 打开仓库的 **Actions** 页，运行 **Build unsigned IPA** 工作流
   （推到 `main` 分支也会自动触发）
3. 构建完成后，在该次运行的 **Artifacts** 里下载 `PKHeXiOS-unsigned-ipa`

产出的是**未签名 IPA**，不需要 Apple 开发者账号，也不需要任何签名证书。

> 版本锁定说明：.NET iOS 工作负载与 Xcode 版本必须严格配对。
> 工作流锁定为 .NET SDK 10.0.401 + 工作负载集 10.0.401 + Xcode 26.6
> （`macos-26` 镜像默认版本）。升级任意一项时必须同步升级其他项。

## 安装到 iPhone（侧载）

用 AltStore / SideStore 等侧载工具安装下载的 IPA，工具会用你的 Apple ID
重新签名。免费 Apple ID 签名有效期 7 天，到期后用侧载工具刷新即可，
App 数据不会丢失。

## 注意事项

- 导入的必须是**已解密的存档本体**：例如 Switch 导出的 `main` 文件、
  3DS 用 Checkpoint/JKSV 导出的存档。加密的原始数据无法识别。
- 修改存档有风险：导出前请确认已备份原存档，导回主机前建议先留一份副本。
- 联机使用修改过的宝可梦可能导致账号被封，后果自负。

## 与 PC 版 PKHeX 的差距（已知限制）

- 不能新建/克隆/删除宝可梦，不能跨世代转换，不能导入 .pk 文件
- 不能改种族、形态、闪光、球种、道具、ID 等高级字段
- 合法性只显示结论和问题数量，不显示详细原因
- 没有批量编辑、事件/神秘礼物、训练家信息编辑等功能
- 界面无精灵图（sprites 属于 Windows 专用绘图库，未移植）

后续版本可逐步补齐，核心库 PKHeX.Core 本身都支持。

## 开发验证

`tools/SmokeTest` 是一个控制台冒烟测试，在任何平台（包括 Linux）运行，
验证 App 用到的全部 PKHeX.Core API：

```bash
dotnet run --project tools/SmokeTest -c Release
```

iOS 目标本身只能在 macOS 上编译（见上）。

## 许可

GPL-3.0-or-later，与上游 PKHeX 一致。PKHeX.Core 版权归其原作者所有。
本项目为非官方移植，与 Nintendo / Game Freak / The Pokémon Company 无关。
