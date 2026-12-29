// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-97DC-F8C1-F36F  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System;
using System.IO;
using System.Text;

namespace LambeeArt.Setup
{
    public static class InstallLog
    {
        private static readonly object Gate = new object();

        public static string LogPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "LambeeArt", "setup.log");
            }
        }

        public static void Write(string message, Exception exception)
        {
            try
            {
                lock (Gate)
                {
                    var path = LogPath;
                    var dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
                    {
                        try { File.Delete(path); } catch { }
                    }

                    var sb = new StringBuilder();
                    sb.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append("] ")
                      .Append(message ?? string.Empty).AppendLine();
                    if (exception != null) sb.AppendLine(exception.ToString());
                    File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
                }
            }
            catch
            {
                // 日志写入失败不影响安装流程
            }
        }
    }
}