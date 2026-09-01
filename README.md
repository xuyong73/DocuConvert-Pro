# DocuConvert Pro v3.7.0

基于 PaddleOCR-VL 的智能文档转换工具，支持将 PDF 和图片转换为 Markdown 格式，保留原始文档的版面布局。

## 功能特性

- **智能版面分析**：使用 PaddleOCR-VL-1.5 模型，精准识别文档中的文字、表格、图片等元素
- **多格式支持**：支持 PDF、PNG、JPG、JPEG、BMP、TIFF、WebP 等格式
- **异步任务处理**：采用异步 API 模式，支持大文件处理，自动轮询任务状态
- **图片自动下载**：自动提取并下载文档中的图片，保持相对路径
- **Markdown 转换**：支持将 Markdown 转换为 DOCX、HTML 格式（需安装 Pandoc）
- **处理速度统计**：实时显示处理进度和速度（页/秒）
- **自动重试机制**：网络异常或服务器错误时自动重试，最多重试 3 次

## 系统要求

- **操作系统**：Windows 10/11（64位）
- **运行环境**：.NET 10.0 Runtime
- **网络连接**：需要连接互联网访问 PaddleOCR API

## 安装说明

1. 下载最新版本的 Release 压缩包
2. 解压到任意目录
3. 运行 `DocuConvertPro.exe`

## 首次使用配置

1. 点击右上角的齿轮图标按钮打开 **配置** 窗口
2. 前往 [百度飞桨平台](https://aistudio.baidu.com/paddleocr) 获取 API 配置
3. 填写以下信息：
   - **API URL**: `https://paddleocr.aistudio-app.com/api/v2/ocr/jobs`
   - **Token**: 您的 API Token
   - **Model**: `PaddleOCR-VL-1.5`（默认）
4. 点击 **保存**

## 使用说明

### 基本操作

1. **选择文件**：点击 **浏览** 按钮选择要转换的 PDF 或图片文件（也支持拖拽）
2. **选择输出目录**：点击 **浏览** 按钮选择 Markdown 文件的保存位置
3. **开始处理**：点击 **开始处理** 按钮
4. **查看结果**：转换完成后，在输出目录中查看 `.md` 文件和图片文件夹

### Markdown 转其他格式

1. 选择 Markdown 文件（`.md` 或 `.markdown`）
2. 在弹出的窗口中选择目标格式（DOCX 或 HTML）
3. 点击 **转换**（需安装 Pandoc）

## 配置参数

| 参数 | 默认值 | 说明 |
|------|--------|------|
| API 请求超时 | 1800 秒 | 单个文件处理的最大等待时间 |
| 图片下载超时 | 600 秒 | 图片下载的最大等待时间 |
| 最大重试次数 | 3 次 | 网络异常时的自动重试次数 |
| 重试间隔 | 10 秒 | 每次重试的间隔时间（指数退避） |
| 轮询间隔 | 5 秒 | 查询任务状态的间隔时间 |
| 并发下载数 | 10 | 同时下载图片的最大数量 |

## 文件结构

```
输出目录/
├── 文档名称.md          # 转换后的 Markdown 文件
└── imgs/                # 提取的图片文件夹
    ├── img_001.png
    ├── img_002.png
    └── ...
```

## 技术架构

- **开发框架**: .NET 10.0 + WPF
- **OCR 引擎**: PaddleOCR-VL-1.5
- **API 模式**: 异步任务提交 + 轮询状态
- **依赖库**:
  - Newtonsoft.Json 13.0.4
  - PDFsharp 6.2.4
  - Microsoft.Extensions.DependencyInjection 10.0.8

## 版本历史

### v3.7.0 (2026-05-18)
- 并发控制增强：归并 CanStartProcessing/CanStartMdConversion 为 CanStartOperation，防止 OCR 与 MD 转换并发执行
- 资源管理修复：Dispose() 现在正确取消并释放正在进行的操作，避免资源泄漏
- 取消逻辑优化：CancelProcessing 仅在有活跃操作时记录日志，消除无操作时的误导信息
- 异常处理改进：PaddleOCRService 重试耗尽时抛出 PaddleOCRException 替代泛型 Exception；ProcessSingleFileAsync 合并冗余 catch 块
- 性能优化：SanitizeFileName 使用 char[] 替代 HashSet→ToArray；BoolToBrushConverter 缓存并冻结 Brush 实例
- 代码精简：移除冗余的 StartMdConversionSafeAsync 包装方法；提取 GetAppConfigDirectory() 消除配置路径重复逻辑
- 修复 ToLower() 为 ToLowerInvariant() 确保文化无关性

### v3.6.0 (2026-05-15)
- 清除无效处理过程：移除未使用的正则表达式（BlockMathDollarRegex、InlineMathDollarRegex）和注释掉的死代码
- 优化数学公式修复逻辑：将符号不配对问题限制在章节内部，避免跨章节扩散
- 性能优化：消除重复文件读取、冗余目录检查和字符串操作
- 代码清理：移除无效的重复正则处理动作

### v3.5.0 (2025-05-12)
- 优化日志输出：去重进度信息，合并完成日志
- 修复处理速度计算：使用 PDF 真实页数替代 API 返回值
- 优化代码质量，清理冗余代码

### v3.4.0 (2025-05-11)
- 升级到 PaddleOCR-VL-1.5 异步 API
- 移除 PDF 拆分模式，简化处理流程
- 添加处理速度统计功能
- 优化代码质量，清理冗余代码

## 常见问题

### Q: 转换失败提示 "提交任务失败: 500"
A: 请检查：
1. API URL 是否正确配置
2. Token 是否有效
3. 文件格式是否受支持

### Q: 图片没有正确下载
A: 图片下载失败不会影响文档转换，可以在日志中查看具体原因。常见原因包括网络问题或图片链接失效。

### Q: 大文件处理超时
A: 可以在配置中增加 "API 请求超时" 时间，或检查网络连接稳定性。

## 许可证

本软件仅供学习和研究使用。使用 PaddleOCR API 需遵守百度飞桨平台的相关服务条款。

---

**DocuConvert Pro** - 让文档转换更简单