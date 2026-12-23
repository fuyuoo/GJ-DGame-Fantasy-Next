using System.Diagnostics.CodeAnalysis;
using Fantasy;
using Fantasy.Database;
using Fantasy.Tasks;
using GameplayContract;

namespace Hotfix;

/// <summary>
/// 取得玩家锁后读存档，请求处理和结清回执共用。读档、恢复的异常由调用方处理：两处的捕获范围不同。
/// </summary>
internal static class MergeSaveAccess
{
    /// <summary>同一角色的读档、结算和写档都在这把锁里；撤销确认（AccountRevocationComponentSystem）也排这把锁。</summary>
    public static FTask<WaitCoroutineLock> Lock(Scene scene, long roleId, string tag)
        => scene.CoroutineLockScheduler.Wait(CoroutineLockType.MergeCommandLock, roleId, tag);

    /// <summary>持锁后调用。</summary>
    public static async FTask<MergeStoredSave> Read(IDatabase database, long roleId)
        => new(await database.Query<MergeSaveData>(roleId, isDeserialize: true));
}

/// <summary>读出的存档，没有存档时 <see cref="Data"/> 为 null。</summary>
internal readonly record struct MergeStoredSave(MergeSaveData? Data) : IDisposable
{
    /// <summary>有存档且是 <paramref name="play"/> 这一版写下的，可以交给它恢复。</summary>
    [MemberNotNullWhen(true, nameof(Data))]
    public bool RunnableBy(IMergePlay play) => Data != null && Data.PlayVersion == play.PlayVersion;

    public void Dispose() => Data?.Dispose();
}
