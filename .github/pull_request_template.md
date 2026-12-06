## 改了什么

<!-- 一句话说明，例如：修复 AAM 齐射在目标离开 X 波段后仍继续发射的问题 -->

## 为什么

<!-- 对应 Issue 编号（如 #12）或使用场景 -->

## 怎么验证的

- [ ] `源码\navalsuite\build.ps1` → `OK -> 8 assemblies`
- [ ] `源码\navalsuite\verify.ps1` / `test_core.ps1`（如涉及补丁目标或配置表）
- [ ] 游戏内实测（附截图 / `[模块]` 日志片段）

## 检查清单

- [ ] 没有把游戏本体、游戏程序集、未授权 mod 放进提交
- [ ] `.ps1` 仍为 UTF-8 BOM，未写死本机绝对路径
- [ ] 新增配置字段有默认值与注释，旧配置读入不崩
- [ ] 如改了版本号，四处已同步（VersionTag.cs / Suite.cs / pack_test_package.ps1 / pack_split.ps1）
