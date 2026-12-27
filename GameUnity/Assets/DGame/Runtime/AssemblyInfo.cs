using System.Runtime.CompilerServices;

// EditMode：整版补丁的启动版本（PatchLaunch）、无进展超时（PatchStall）、后台执行方式（PatchRuntime.InBackground），
// 以及直接写入状态和重读等待（PatchStore.Save、ReadRetryWait）。
[assembly: InternalsVisibleTo("DGame.Tooling.Editor.Tests")]
