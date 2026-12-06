namespace War3weMcp.Shared.Windows;

/// <summary>A visible top-level window of the editor process.</summary>
public readonly record struct TopLevelWindow(IntPtr Handle, string Title, string ClassName);
