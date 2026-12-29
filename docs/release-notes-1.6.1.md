# Bing.Extensions.Swashbuckle 1.6.1 发布说明

当前为本地和 CI 验证用候选版本，尚未发布至 NuGet.org。已有的 `v1.6.0` 标签不包含这些修复。

## 安装与升级

从本地候选源还原时，将核心包和所使用的可选模块统一到 1.6.1。目标框架及依赖范围沿用 [1.6.0 兼容矩阵](release-notes-1.6.0.md#选择安装内容)。从 1.5.4 迁移请先阅读[升级指南](upgrade-guide.md)。

```xml
<ItemGroup>
  <PackageReference Include="Bing.Extensions.Swashbuckle" Version="1.6.1" />
</ItemGroup>
```

## 需要复核的行为

- Swagger UI 在 CSP 页面首次加载预设脚本失败时，使用原地址及原 nonce 重试一次。若仍失败，页面会提示刷新。持续失败时应检查资源部署和 CSP 配置。
- 默认及项目自定义 Swagger UI 首页适配移动视口。自行提供 HTML 模板的宿主仍需自行声明 viewport。
- 登录页显示键盘焦点。Scalar 窄屏调试地址分行显示，较长路径仍可滚动查看。Knife4j 改善折叠导航的点击区域及表格横滑提示。
- [独立消费验收](clean-checkout.md)在 .NET 8、9、10 下运行移动布局断言。浏览器模拟结果不涵盖真实设备的系统 WebView。

历史 OpenAPI 契约基线仍未批准，尚未执行历史契约比较。
