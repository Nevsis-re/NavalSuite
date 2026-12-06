# 发行包下载

二进制发行包**不在 git 仓库里**（避免历史膨胀），统一放在 GitHub Releases：

- 最新版：<https://github.com/Nevsis-re/NavalSuite/releases/latest>
- 全部版本：<https://github.com/Nevsis-re/NavalSuite/releases>

每个 Release 附带这些文件（与 `源码\` 里的同版本源码一一对应）：

| 文件 | 说明 |
| --- | --- |
| `NavalSuite_测试包_V*.zip` | 一次装全（9 个插件 + 框架 + 配置表 + 编辑器 + 安装/卸载脚本 + 文档） |
| `NaSFoundation_套件_V*.zip` | 启动器 + 框架 + 9 个 mod zip + fa18（给用启动器的人） |
| `分装\*.zip` | 独立包：01 启动器 / 02 框架 / 03 插件×9 / 04 配置表 / 05 编辑器 / 06 fa18 / 07 源码 |
| `NavalSuite_源码_V*.zip` | 与仓库同内容的源码快照（不含 git 历史） |
| `SHA256.txt` | 上面所有文件的校验值 |

## 校验下载是否完整

```powershell
Get-FileHash .\NavalSuite_测试包_V1.0-nevsis(34).zip -Algorithm SHA256
# 与 SHA256.txt / Releases 页里写的哈希比对
```

仓库里的 `SHA256.txt` 只是**同版本发布时**留下的校验清单，实际下载请以 Releases 页附件为准；
两者不一致时以 Releases 为准（Release 附件可能因重新打包而变化）。

## 关于源码

- 想读/改代码：直接 `git clone https://github.com/Nevsis-re/NavalSuite`，看 `源码\`。
- 只想拿一份干净源码快照（不含 `.git`）：下 Release 里的 `NavalSuite_源码_V*.zip`。

## 许可提醒

发行包里的 `fa18` 演示 mod 由 **tsw** 制作并经其授权集成，版权归原作者；二次分发请遵守原作者许可。
游戏本体与游戏程序集**不随任何包分发**。
