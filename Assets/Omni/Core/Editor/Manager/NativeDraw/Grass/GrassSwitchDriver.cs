using System;
using System.IO;
using Phase = Omni.Editor.Manager.NativeDraw.Grass.GrassSwitchIntent.Phase;

namespace Omni.Editor.Manager.NativeDraw.Grass
{
    /// <summary>排他を保持した呼出し側の下で、Grass 操作の要求と確認を段階的に記録する。</summary>
    internal sealed class GrassSwitchDriver
    {
        private readonly string path;
        internal GrassSwitchDriver(string path) { this.path = Path.GetFullPath(path); }
        internal GrassSwitchIntent Read() => GrassSwitchIntent.Decode(File.ReadAllBytes(path));

        /// <summary>生成前に要求を永続化する。例外や reload 後は同じ生成を自動再実行しない。</summary>
        internal void RequestImport(Action begin)
        {
            if (begin == null) throw new ArgumentNullException(nameof(begin));
            var current = Read();
            current.SaveNext(path, current.Advance(Phase.Prepared, Phase.ImportRequested));
            begin();
        }

        /// <summary>コンパイル等の既存証拠を呼出し側が確認できた場合だけ import 完了を記録する。</summary>
        internal void ConfirmImport(Func<bool> verified)
        {
            if (verified == null) throw new ArgumentNullException(nameof(verified));
            var current = Read();
            var next = current.Advance(Phase.ImportRequested, Phase.Imported);
            if (!verified()) throw new InvalidOperationException("Grass import evidence is incomplete.");
            current.SaveNext(path, next);
        }

        internal void RequestApply(Func<bool> registrationActive, Action apply)
        {
            if (registrationActive == null) throw new ArgumentNullException(nameof(registrationActive));
            if (!registrationActive()) throw new InvalidOperationException("Grass registration is not active.");
            Execute(Phase.Registered, Phase.ApplyRequested, Phase.Applied, apply);
        }
        internal void RequestRestore(Action restore) => Execute(Phase.Applied, Phase.RestoreRequested, Phase.Restored, restore);
        /// <summary>要求中の復元を、呼出し側が検証と再実行の安全性を保証する処理で完了する。</summary>
        internal void RecoverPendingRestore(Action recover)
        {
            if (recover == null) throw new ArgumentNullException(nameof(recover));
            var pending = Read();
            if (pending.Current != Phase.RestoreRequested)
                throw new InvalidOperationException("Grass restoration is not awaiting recovery.");
            recover();
            pending.SaveNext(path, pending.Advance(Phase.RestoreRequested, Phase.Restored));
        }

        /// <summary>生成済み資産の登録を行い、完了記録後にのみ登録の所有権を返す。</summary>
        internal IDisposable RequestApplyRegistration(Func<IDisposable> apply)
        {
            if (apply == null) throw new ArgumentNullException(nameof(apply));
            var current = Read();
            var pending = current.Advance(Phase.Imported, Phase.RegistrationRequested);
            current.SaveNext(path, pending);
            return CompletePendingRegistration(pending, apply);
        }

        /// <summary>要求中の登録を、呼出し側が検証済みの復旧処理で再確立する。</summary>
        internal IDisposable RecoverPendingRegistration(Func<IDisposable> recover)
        {
            if (recover == null) throw new ArgumentNullException(nameof(recover));
            var pending = Read();
            if (pending.Current != Phase.RegistrationRequested)
                throw new InvalidOperationException("Grass registration is not awaiting recovery.");
            return CompletePendingRegistration(pending, recover);
        }

        private IDisposable CompletePendingRegistration(GrassSwitchIntent pending, Func<IDisposable> apply)
        {
            IDisposable registration = null;
            try
            {
                registration = apply() ?? throw new InvalidOperationException("Grass registration is unavailable.");
                pending.SaveNext(path, pending.Advance(Phase.RegistrationRequested, Phase.Registered));
                return registration;
            }
            catch (Exception original)
            {
                if (registration != null)
                {
                    try { registration.Dispose(); }
                    catch (Exception cleanup) { throw new AggregateException("Grass registration and cleanup failed.", original, cleanup); }
                }
                throw;
            }
        }

        private void Execute(Phase expected, Phase requested, Phase completed, Action action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            var current = Read();
            var pending = current.Advance(expected, requested);
            current.SaveNext(path, pending);
            action();
            // 操作途中の例外・プロセス終了・記録失敗では要求中を残し、再実行しない。
            pending.SaveNext(path, pending.Advance(requested, completed));
        }
    }
}
