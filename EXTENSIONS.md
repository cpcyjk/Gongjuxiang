# 拖放扩展开发

自制普通扩展使用 ZIP 根目录唯一的 `manifest.json`。清单使用 UTF-8，最大 32 KB，ZIP 最大 128 KB。不要包含父文件夹、脚本或程序。所有内置和示例清单位于 [src/manifests](src/manifests)。

## 制作清单工具

将以下内容保存为 UTF-8 的 `manifest.json`：

```json
{
  "id": "travel-list",
  "version": 1,
  "name": "旅行清单",
  "description": "出发前核对随身物品",
  "kind": "checklist",
  "items": ["身份证", "充电器", "钥匙"]
}
```

在该文件所在目录执行 `Compress-Archive -LiteralPath .\manifest.json -DestinationPath .\travel-list.zip`。将 ZIP 拖入主窗口，或选择「部署扩展包」。更新时保留 id 并递增 version。

- id 长度 2 至 40，以小写英文字母开头，后续可使用小写字母、数字或短横线。version 从整数 1 开始。
- checklist 接受 1 至 100 个不重复的字符串。converter 通过 from、to、factor 和 offset 定义单位与线性换算，参见[温度换算](src/manifests/temperature.json)。
- vault、settings、audio 对应随程序提供的三个包。filesafe 和 performance 需要宿主已有的对应实现。性能监测由 [OptionalTool.cs](src/OptionalTool.cs) 核验配套组件。新增原生能力需要修改并重新构建宿主。

## 性能监测单包更新

性能监测 v4 起使用固定格式的签名 ZIP。主程序内置发布公钥，签名验证通过后加载配套组件。自行创建发布身份时请妥善保管 private 目录，避免向他人分发私钥。详情见[构建说明](构建说明.md)。

## 开发目录

`src/build.ps1` 编译主程序、配置程序、卸载收尾程序和采样 DLL。根目录的 `扩展打包.ps1` 另生成旧版兼容补丁和最小重建源码包。完整仓库还包含发布脚本、工作流和测试资料。

`DropTest.cs` 是自动化拖放测试入口。`tests` 保存独立回归测试源码和 D3D11 基准程序，供开发时参考，默认构建不执行这些辅助程序。图标资源已包含在 src 中，tools 提供保险箱图标生成源码。
