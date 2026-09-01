using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace DocuConvertPro.Services
{
    public partial class MDConvServices(ILogService logService) : IMDConvService
    {
        public async Task<bool> ConvertMarkdownAsync(string inputFilePath, string outputDirectory, string targetFormat, CancellationToken cancellationToken = default)
        {
            var outputFilePath = AppUtility.GetOutputFilePath(inputFilePath, outputDirectory, targetFormat, logService);
            return await ConvertMarkdownCoreAsync(inputFilePath, outputFilePath, targetFormat, cancellationToken);
        }

        private async Task<bool> ConvertMarkdownCoreAsync(string inputFilePath, string outputFilePath, string format, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var (pandocAvailable, _) = await IsPandocAvailableAsync();
            if (!pandocAvailable)
            {
                throw ConversionException.ToolNotFound("Pandoc");
            }

            var processedContent = await PreprocessMarkdownContentAsync(inputFilePath, cancellationToken);
            var processedDir = Path.GetDirectoryName(inputFilePath) ?? Environment.CurrentDirectory;

            cancellationToken.ThrowIfCancellationRequested();

            string arguments;
            if (format.Equals("docx", StringComparison.OrdinalIgnoreCase))
            {
                arguments = $"-f markdown+tex_math_dollars -t docx --mathml -o \"{outputFilePath}\" -";
                var templateFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reference.docx");
                if (File.Exists(templateFilePath)) arguments += $" --reference-doc=\"{templateFilePath}\"";
                var inputDir = Path.GetDirectoryName(inputFilePath);
                if (!string.IsNullOrEmpty(inputDir))
                {
                    arguments += $" --resource-path=\"{processedDir}\"";
                    if (!string.Equals(Path.GetFullPath(inputDir), Path.GetFullPath(processedDir), StringComparison.OrdinalIgnoreCase))
                        arguments += Path.PathSeparator + $"\"{inputDir}\"";
                }
                arguments += " --standalone --table-caption-position=above --list-tables --syntax-highlighting=tango";
            }
            else if (format.Equals("html", StringComparison.OrdinalIgnoreCase))
            {
                arguments = $"-f markdown+tex_math_dollars -t html --mathml --standalone -o \"{outputFilePath}\" -";
                var cssTableStyle = "\n<style>\ntable { border-collapse: collapse; border: 2px solid black; margin: 10px 0; }\nth, td { border: 1px solid black; padding: 8px; text-align: left; }\nth { background-color: #f2f2f2; font-weight: bold; }\n</style>";
                if (!processedContent.Contains("<style") && !processedContent.Contains("border-collapse") && processedContent.Contains("</head>"))
                {
                    processedContent = processedContent.Replace("</head>", cssTableStyle + "\n</head>");
                }
            }
            else
            {
                throw ConversionException.Failed("markdown", format);
            }

            arguments += " --wrap=preserve";
            logService.LogInfo($"开始转换：{Path.GetFileName(inputFilePath)} -> {format.ToUpper()}");

            var (success, _, error) = await AppUtility.ExecuteCommandWithInputAsync("pandoc", arguments, processedContent, 600, processedDir, cancellationToken);
            if (success) { logService.LogInfo($"转换成功！输出文件：{Path.GetFileName(outputFilePath)}"); return true; }
            else { return await HandleConversionError(error, outputFilePath); }
        }

        private async Task<(bool available, string path)> IsPandocAvailableAsync()
        {
            var commandFormats = new[] { "pandoc", "pandoc.exe" };
            var commonPaths = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Pandoc", "pandoc.exe"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Pandoc", "pandoc.exe"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Pandoc", "pandoc.exe") };
            var result = await AppUtility.CheckToolAvailabilityAsync(commandFormats, commonPaths, "--version");
            if (!result.available) logService.LogWarning("pandoc 检测失败，请确保已正确安装并添加到 PATH 环境变量中");
            return result;
        }

        private async Task<bool> HandleConversionError(string error, string outputFilePath)
        {
            if (error.Contains("pandoc") && error.Contains("not found")) { logService.LogError("pandoc 未安装或未添加到系统 PATH 中"); return false; }
            if (error.Contains("Resource not found") || error.Contains("Could not fetch resource") || error.Contains("replacing image with description"))
            {
                logService.LogWarning($"图片资源缺失：{error}");
                if (File.Exists(outputFilePath) && new FileInfo(outputFilePath).Length > 0)
                {
                    logService.LogError($"文件生成不完整，可能缺少图片资源：{Path.GetFileName(outputFilePath)}");
                    return false;
                }
                else
                {
                    logService.LogError("文件生成失败");
                    await LogDependencyInfo();
                    return false;
                }
            }
            if (error.Contains("Permission denied") || error.Contains("Access denied")) { logService.LogError("文件访问权限不足"); return false; }
            if (error.Contains("No space left") || error.Contains("disk full")) { logService.LogError("磁盘空间不足"); return false; }
            if (error.Contains("timeout") || error.Contains("timed out")) { logService.LogError("转换过程超时"); return false; }
            logService.LogError($"转换失败：{error}"); await LogDependencyInfo(); return false;
        }

        private async Task LogDependencyInfo()
        {
            logService.LogInfo("Pandoc 下载地址：https://pandoc.org/installing.html");
            var (available, _) = await IsPandocAvailableAsync();
            logService.LogInfo($"Pandoc: {(available ? "已安装" : "未安装")}");
        }

        internal static string ApplyAllFixes(string content)
        {
            content = ApplyMathFixesPerSection(content);

            if (content.Contains('<'))
            {
                content = ConvertHtmlImageDivsToMarkdown(content);
                content = ConvertHtmlImagesToMarkdown(content);
                content = ConvertHtmlTablesToMarkdown(content);
                content = ConvertCenterDivsToMarkdown(content);
                content = EscapeNonAllowedHtmlTags(content);
            }

            content = CollapseMultipleNewlines(content);
            return content;
        }

        /// <summary>
        /// 按标题拆分章节，在每个章节内部独立修复数学公式，避免跨章节扩散
        /// </summary>
        private static string ApplyMathFixesPerSection(string content)
        {
            var lines = content.Replace("\r\n", "\n").Split('\n');
            var result = new StringBuilder(content.Length);
            var currentSection = new StringBuilder();

            foreach (var line in lines)
            {
                if (IsHeadingLine(line))
                {
                    FlushCurrentSection();
                }
                currentSection.Append(line);
                currentSection.Append('\n');
            }
            FlushCurrentSection();

            void FlushCurrentSection()
            {
                if (currentSection.Length == 0) return;
                currentSection.Length--;
                var sectionContent = currentSection.ToString();
                sectionContent = FixUnpairedDollarBlocks(sectionContent);
                sectionContent = FixInlineMathAndDollars(sectionContent);
                result.Append(sectionContent);
                result.Append('\n');
                currentSection.Clear();
            }

            // 移除末尾多余的换行
            if (result.Length > 0 && result[^1] == '\n')
                result.Length--;
            return result.ToString();
        }

        private static bool IsHeadingLine(string line)
        {
            var trimmed = line.TrimStart();
            if (trimmed.Length < 2) return false;
            if (trimmed[0] != '#') return false;
            // 确保 # 后面紧跟空格（是标题），而不是 #NotHeading
            int hashCount = 0;
            while (hashCount < trimmed.Length && trimmed[hashCount] == '#')
                hashCount++;
            return hashCount >= 1 && hashCount <= 6 && hashCount < trimmed.Length && trimmed[hashCount] == ' ';
        }

        private static string FixInlineMathAndDollars(string content)
        {
            content = BlockMathBracketRegex().Replace(content, m => $"$${m.Groups[1].Value.Trim()}$$");

            var blocks = new List<string>();
            var temp = BlockMathRegex().Replace(content, m =>
            {
                string formula = m.Groups[1].Value.Trim();

                var sb = new StringBuilder(formula.Length);
                for (int i = 0; i < formula.Length; i++)
                {
                    if (formula[i] == '$')
                    {
                        if (i + 1 < formula.Length && formula[i + 1] == '$')
                        {
                            sb.Append("$$");
                            i++;
                        }
                    }
                    else
                    {
                        sb.Append(formula[i]);
                    }
                }
                formula = sb.ToString();

                int beginCount = CountOccurrences(formula, @"\begin{");
                int endCount = CountOccurrences(formula, @"\end{");
                if (beginCount > endCount)
                {
                    for (int i = 0; i < beginCount - endCount; i++)
                        formula += @"\end{array}";
                }
                else if (endCount > beginCount)
                {
                    for (int i = 0; i < endCount - beginCount; i++)
                        formula = @"\begin{array}{l}" + formula;
                }

                blocks.Add($"$${formula}$$");
                return $"__BLK_{blocks.Count - 1}__";
            });

            temp = InlineMathBracketRegex().Replace(temp, m => $"${m.Groups[1].Value.Trim()}$");

            var lines = temp.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Contains("__BLK_")) continue;

                int dollarCount = 0;
                int idx = 0;
                while ((idx = line.IndexOf('$', idx)) >= 0)
                {
                    dollarCount++;
                    idx++;
                }

                if (dollarCount > 0 && dollarCount % 2 != 0)
                    lines[i] = line.TrimEnd() + "$";
            }
            temp = string.Join("\n", lines);

            temp = InlineMathDollarSpaceRegex().Replace(temp, "$");
            temp = SpaceInlineMathDollarRegex().Replace(temp, "$");

            for (int i = 0; i < blocks.Count; i++)
                temp = temp.Replace($"__BLK_{i}__", blocks[i]);

            return temp;
        }

        private static int CountOccurrences(string text, string pattern)
        {
            int count = 0;
            int idx = 0;
            while ((idx = text.IndexOf(pattern, idx, StringComparison.Ordinal)) >= 0)
            {
                count++;
                idx += pattern.Length;
            }
            return count;
        }

        private static string FixUnpairedDollarBlocks(string content)
        {
            int count = CountOccurrences(content, "$$");
            if (count % 2 == 0) return content;

            int lastIdx = content.LastIndexOf("$$", StringComparison.Ordinal);
            if (lastIdx >= 0)
            {
                int insertPos = lastIdx + 2;
                if (insertPos < content.Length && content[insertPos] == '\n')
                    insertPos++;
                return content.Insert(insertPos, "$$\n");
            }

            return content.TrimEnd() + "\n$$\n";
        }

        private async Task<string> PreprocessMarkdownContentAsync(string inputFilePath, CancellationToken cancellationToken = default)
        {
            var content = await File.ReadAllTextAsync(inputFilePath, cancellationToken);
            try
            {
                return ApplyAllFixes(content);
            }
            catch (Exception ex)
            {
                logService.LogWarning($"预处理文件时发生异常: {ex.Message}，将使用原始文件。");
                return content;
            }
        }

        private static string ConvertHtmlImageDivsToMarkdown(string content)
        {
            content = ImageWithCaptionRegex().Replace(content, m =>
            {
                var src = m.Groups[1].Value;
                var caption = m.Groups[2].Value.Trim();
                return $"![{caption}]({src})";
            });

            content = ImageInDivRegex().Replace(content, m =>
            {
                var src = m.Groups[1].Value;
                var alt = m.Groups[2].Value;
                return string.IsNullOrEmpty(alt) ? $"![]({src})" : $"![{alt}]({src})";
            });

            return content;
        }

        private static string ConvertHtmlImagesToMarkdown(string content) => HtmlImageRegex().Replace(content, m =>
        {
            var src = m.Groups[1].Value; var alt = m.Groups[2].Value; var width = m.Groups[3].Value;
            if (!src.StartsWith("http") && !src.StartsWith('/') && !Path.IsPathRooted(src)) src = "./" + src;
            var markdownImage = $"![{alt}]({src})";
            return !string.IsNullOrEmpty(width) ? $"![{alt} (宽度：{width})]({src})" : markdownImage;
        });

        private static string ConvertHtmlTablesToMarkdown(string content) => HtmlTableRegex().Replace(content, m =>
        {
            var tableHtml = m.Groups[1].Value; var rows = TableRowRegex().Matches(tableHtml);
            if (rows.Count == 0) return m.Value; var markdownRows = new List<string>();
            for (int i = 0; i < rows.Count; i++)
            {
                var cells = TableCellRegex().Matches(rows[i].Groups[1].Value);
                var cleanedCells = cells.Cast<Match>().Select(cell => HtmlTagRegex().Replace(cell.Groups[1].Value, "").Trim()).Select(cellContent => System.Net.WebUtility.HtmlDecode(cellContent).Replace("\n", " ").Replace("\r", "")).Select(cellContent => string.IsNullOrEmpty(cellContent) ? " " : cellContent).ToList();
                if (cleanedCells.Count > 0)
                {
                    markdownRows.Add("| " + string.Join(" | ", cleanedCells) + " |");
                    if (i == 0) markdownRows.Add("| " + string.Join(" | ", Enumerable.Repeat("---", cleanedCells.Count)) + " |");
                }
            }
            return string.Join("\n", markdownRows) + "\n\n";
        });

        private static string ConvertCenterDivsToMarkdown(string content)
        {
            return CenterDivTextRegex().Replace(content, m =>
            {
                var inner = m.Groups[1].Value;
                if (inner.Contains("<img", StringComparison.OrdinalIgnoreCase))
                    return m.Value;
                var innerContent = HtmlTagRegex().Replace(inner, "").Trim();
                return string.IsNullOrEmpty(innerContent) ? "" : $"**{innerContent}**";
            });
        }

        private static readonly HashSet<string> AllowedHtmlTags = new(StringComparer.OrdinalIgnoreCase)
        {
            "div", "span", "img", "br", "hr", "table", "tr", "td", "th",
            "thead", "tbody", "tfoot", "figure", "figcaption"
        };

        private static string EscapeNonAllowedHtmlTags(string content)
        {
            if (string.IsNullOrEmpty(content)) return content;
            return HtmlTagWithNameRegex().Replace(content, m =>
            {
                var tagName = m.Groups[1].Value;
                if (AllowedHtmlTags.Contains(tagName))
                    return m.Value;
                var fullTag = m.Value;
                return string.Concat("&lt;", fullTag.AsSpan(1, fullTag.Length - 2), "&gt;");
            });
        }

        private static string CollapseMultipleNewlines(string content) => ExcessiveNewlineRegex().Replace(content, "\n\n");

        [GeneratedRegex(@"\\\[(.*?)\\\]", RegexOptions.Singleline | RegexOptions.Multiline)]
        private static partial Regex BlockMathBracketRegex();

        [GeneratedRegex(@"\\\((.*?)\\\)", RegexOptions.Singleline | RegexOptions.Multiline)]
        private static partial Regex InlineMathBracketRegex();

        [GeneratedRegex(@"<img\s+[^>]*src=[""']([^""']+)[""'][^>]*(?:alt=[""']([^""']*)[""'])?[^>]*(?:width=[""']([^""']*)[""'])?[^>]*?/?\s*>", RegexOptions.IgnoreCase)]
        private static partial Regex HtmlImageRegex();

        [GeneratedRegex(@"<div\s+style=""text-align:\s*center;"">\s*<img\s+[^>]*src=[""']([^""']+)[""'][^>]*/?>\s*</div>\s*<div\s+style=""text-align:\s*center;"">([^<]*)</div>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
        private static partial Regex ImageWithCaptionRegex();

        [GeneratedRegex(@"<div\s+style=""text-align:\s*center;"">\s*<img\s+[^>]*src=[""']([^""']+)[""'][^>]*(?:alt=[""']([^""']*)[""'])?[^>]*/?>\s*</div>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
        private static partial Regex ImageInDivRegex();

        [GeneratedRegex(@"<table[^>]*>(.*?)</table>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
        private static partial Regex HtmlTableRegex();

        [GeneratedRegex(@"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline)]
        private static partial Regex TableRowRegex();

        [GeneratedRegex(@"<t[dh][^>]*>(.*?)</t[dh]>", RegexOptions.Singleline)]
        private static partial Regex TableCellRegex();

        [GeneratedRegex(@"<[^>]+>")]
        private static partial Regex HtmlTagRegex();

        [GeneratedRegex(@"\$[ \t]+")]
        private static partial Regex InlineMathDollarSpaceRegex();

        [GeneratedRegex(@"[ \t]+\$")]
        private static partial Regex SpaceInlineMathDollarRegex();

        [GeneratedRegex(@"\$\$(.*?)\$\$", RegexOptions.Singleline)]
        private static partial Regex BlockMathRegex();

        [GeneratedRegex(@"<div\s+style=""text-align:\s*center;"">(.*?)</div>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
        private static partial Regex CenterDivTextRegex();

        [GeneratedRegex(@"</?([a-zA-Z]\w*)(?:\s[^>]*)?\s*/?\s*>", RegexOptions.Singleline)]
        private static partial Regex HtmlTagWithNameRegex();

        [GeneratedRegex(@"\n{3,}")]
        private static partial Regex ExcessiveNewlineRegex();
    }
}
