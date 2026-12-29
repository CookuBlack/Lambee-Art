// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-5B6C-3FF4-88CB  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Text;

namespace SheepComfy.App.Services;

/// <summary>把未处理异常写入 WorkData/app.log，方便排查界面加载失败等问题。</summary>
public static class AppLog
{
    private static readonly object Lock = new();

    public static void Write(string message, Exception? exception = null)
    {
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "WorkData");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "app.log");
            var sb = new StringBuilder();
            sb.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}");
            if (exception is not null) sb.AppendLine(exception.ToString());
            lock (Lock)
            {
                // 日志超过 2 MB 时轮转保留一份旧日志，避免长期运行无限膨胀。
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 2 * 1024 * 1024)
                {
                    try { File.Move(path, path + ".old", overwrite: true); } catch { }
                }
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // 日志失败不能影响主流程
        }
    }
}
