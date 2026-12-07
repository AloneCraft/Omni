using System;
using System.Collections.Generic;
using UnityEngine;
using L = Omni.Logical;

namespace Omni.Asteria
{
    /// <summary>AsteriaStreetが保有する14体と各PlayableGraphの一元的なライフサイクル管理です。</summary>
    public sealed class AsteriaStreetActorCollection : IDisposable
    {
        private readonly Dictionary<string, AsteriaStreetActorOwner> owners = new(StringComparer.Ordinal);
        private AsteriaStreetActorAssets assets;
        private L.Quaternion androidCorrection, mechCorrection;
        private bool useRadialMaterials, configured, disposed;
        private Transform site;
        private double siteY, siteZ;

        public int Count => owners.Count;

        /// <summary>14体のID、PlayableGraph、finite/raw姿勢の実行時観測値です。</summary>
        public string Describe()
        {
            var text = new System.Text.StringBuilder();
            text.Append("actors=").Append(owners.Count).Append(" expected=").Append(AsteriaStreetActorLayout.Placements.Count);
            foreach (KeyValuePair<string, AsteriaStreetActorOwner> item in owners)
                text.AppendLine().Append("  ").Append(item.Key).Append(' ').Append(item.Value.Describe());
            return text.ToString();
        }

        /// <summary>資産、種別別の正面補正、材質経路を明示設定します。未設定のままactorは生成できません。</summary>
        public void Configure(AsteriaStreetActorAssets actorAssets, L.Quaternion androidFacingCorrection,
            L.Quaternion mechFacingCorrection, bool useRadial)
        {
            ThrowIfDisposed();
            if (owners.Count != 0) throw new InvalidOperationException("表示中のactor構成は置き換えられません。先に破棄してください。");
            if (actorAssets == null || actorAssets.android == null || actorAssets.mech == null)
                throw new ArgumentException("Android/Mech actor資産が必要です。");
            androidCorrection = Normalize(androidFacingCorrection, nameof(androidFacingCorrection));
            mechCorrection = Normalize(mechFacingCorrection, nameof(mechFacingCorrection));
            assets = actorAssets; useRadialMaterials = useRadial; configured = true;
        }

        public void Show(Transform actorSite, AsteriaStreetFrame frame)
        {
            ThrowIfDisposed();
            if (!configured) throw new InvalidOperationException("actor資産・正面補正・材質経路が明示Configureされていません。");
            if (actorSite == null || !frame.IsValid) throw new ArgumentException("SiteまたはStreetFrameが無効です。");
            if (owners.Count != 0 && (site != actorSite || siteY != frame.SiteY || siteZ != frame.SiteZ)) DestroyAll();
            site = actorSite;
            if (owners.Count == 0)
            {
                try
                {
                    foreach (AsteriaStreetActorPlacement placement in AsteriaStreetActorLayout.Placements)
                    {
                        AsteriaStreetActorAssets.Actor actor = placement.Kind == AsteriaStreetActorKind.Android ? assets.android : assets.mech;
                        L.Quaternion correction = placement.Kind == AsteriaStreetActorKind.Android ? androidCorrection : mechCorrection;
                        // Blenderの北軸からUnityの+Zへ移したyawは符号を反転する。
                        if (!L.Quaternion.TryFromFloat4(0, -Mathf.Sin((float)placement.SourceYawRadians * 0.5f), 0,
                                Mathf.Cos((float)placement.SourceYawRadians * 0.5f), out L.Quaternion baseYaw) ||
                            !L.Quaternion.TryMultiply(baseYaw, correction, out L.Quaternion rotation) ||
                            !L.Quaternion.TryNormalize(rotation, out L.Quaternion normalizedRotation))
                            throw new InvalidOperationException("actorの局所回転をLogical Quaternionへ変換できません: " + placement.Id);
                        owners.Add(placement.Id, new AsteriaStreetActorOwner(actorSite, frame, placement, actor,
                            actor.animatorPath, useRadialMaterials, normalizedRotation));
                    }
                }
                catch { DestroyAll(); throw; }
                siteY = frame.SiteY;
                siteZ = frame.SiteZ;
            }
            try
            {
                foreach (AsteriaStreetActorOwner owner in owners.Values) owner.Show();
            }
            catch { DestroyAll(); throw; }
        }

        public void Hide()
        {
            ThrowIfDisposed();
            foreach (AsteriaStreetActorOwner owner in owners.Values) owner.Hide();
        }

        public void Tick(float deltaSeconds)
        {
            if (disposed) return;
            List<string> expired = null;
            try
            {
                foreach (KeyValuePair<string, AsteriaStreetActorOwner> item in owners)
                    if (item.Value.Tick(deltaSeconds)) (expired ??= new List<string>()).Add(item.Key);
            }
            catch { DestroyAll(); throw; }
            if (expired != null) foreach (string id in expired) owners.Remove(id);
        }

        /// <summary>IDを明示指定してIdle/WalkInPlaceを切り替えます。配置や移動経路は変更しません。</summary>
        public bool Play(string id, AsteriaStreetActorMotion motion)
        {
            ThrowIfDisposed();
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("actor IDが必要です。", nameof(id));
            if (!owners.TryGetValue(id, out AsteriaStreetActorOwner owner)) return false;
            owner.Play(motion);
            return true;
        }

        public void DestroyAll()
        {
            foreach (AsteriaStreetActorOwner owner in owners.Values) owner.Dispose();
            owners.Clear(); site = null;
        }

        private static L.Quaternion Normalize(L.Quaternion value, string parameter)
        {
            if (!L.Quaternion.TryNormalize(value, out L.Quaternion result))
                throw new ArgumentException("回転補正が無効です。", parameter);
            return result;
        }

        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(AsteriaStreetActorCollection));
        }

        /// <summary>Street破棄時に全actorとPlayableGraphを解放します。</summary>
        public void Dispose()
        {
            if (disposed) return;
            DestroyAll(); disposed = true;
        }
    }
}
