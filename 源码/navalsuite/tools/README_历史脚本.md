# tools 目录说明（历史脚本）

本目录下的 install_editor.ps1、install_tools.ps1、pack_dist.ps1、part_index.ps1
是 **旧版**（<旧项目根> 重建 Assembly-CSharp 时期）的工具，路径与流程都已过时，仅作历史留档，不再维护。

当前可用的工具在 <项目根>\工具\tools\：
- split_part_data.ps1      从游戏配置生成「只含原版」副本
- export_parts_tables.ps1  导出零件与配置表
- export_mod_parts.ps1     导出 MOD 零件参考
- pack_test_package.ps1    合并测试包
- pack_split.ps1           分装打包（启动器/框架/插件/配置表/编辑器/fa18）
- install_template.ps1     安装脚本模板