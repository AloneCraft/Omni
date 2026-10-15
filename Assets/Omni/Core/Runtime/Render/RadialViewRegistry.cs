using System;
using System.Collections.Generic;
using System.Threading;
using Omni.Diagnostics;
using UnityEngine;

namespace Omni{
    /// <summary>
    /// カメラ描画ごとの不変<see cref="Omni.Rendering.Radial.ViewSnapshot"/>を、Unity 6000の
    /// <see cref="EntityId"/> viewIDで管理するレジストリです。BRGのculling callbackは
    /// <c>context.viewID.GetEntityId()</c>で得た値から本レジストリを読むため、
    /// Shader.SetGlobal*をカメラ状態の正本にしません。SaturnシーンのMesoリングBRG描画で使用します。
    /// </summary>
    public static class RadialViewRegistry{
        private sealed class Entry{
            private readonly WeakReference<Camera> m_Camera;

            internal Entry(Camera camera,in Omni.Rendering.Radial.ViewSnapshot snapshot){
                this.m_Camera=new WeakReference<Camera>(camera);
                this.Snapshot=snapshot;
            }

            internal Omni.Rendering.Radial.ViewSnapshot Snapshot{get;private set;}

            internal void Update(in Omni.Rendering.Radial.ViewSnapshot snapshot){
                this.Snapshot=snapshot;
            }

            internal bool IsOwnerAlive(){
                return this.m_Camera.TryGetTarget(out Camera camera)&&camera!=null;
            }
        }

        private static readonly object s_Gate=new();
        private static readonly Dictionary<ulong,Entry> s_EntriesByViewKey=new();
        // EntityIdはUnity 6000の値型ですが、既定EqualityComparer経由ではPlayer hot pathで
        // boxingされます。Camera/viewの正規キーは既にEntityId.ToULongで定義されているため、
        // 辞書もulongへ統一し、毎Camera描画のPublish/TryGetCameraを割り当てなしにします。
        private static readonly Dictionary<ulong,ulong> s_ViewKeyByCameraId=new();
        private static readonly List<ulong> s_StaleViewKeys=new();
        private static ulong s_NextFrameRevision;
        private static int s_CurrentUnityFrameIndex=-1;
        private static int s_EntryCreationCount;

        /// <summary>現在保持しているビュー状態数です。テストと診断HUDから使用します。</summary>
        internal static int Count{
            get{
                lock(s_Gate){
                    return s_EntriesByViewKey.Count;
                }
            }
        }

        /// <summary>
        /// 現在のRegistry lifecycleで生成したEntry数です。毎Camera描画でEntryを作り直して
        /// いないことをテストと診断から確認するために使用します。
        /// </summary>
        internal static int EntryCreationCount{
            get{
                lock(s_Gate){
                    return s_EntryCreationCount;
                }
            }
        }

        /// <summary>
        /// 描画直前に生成したRadialビュー状態を公開します。
        /// </summary>
        /// <param name="camera">状態を所有するカメラ。nullは受け付けません。</param>
        /// <param name="viewId">Camera componentのEntityId。BRG callbackのviewIDと同じ値を渡します。</param>
        /// <param name="draft">revision未採番の不変Snapshot草案です。</param>
        /// <param name="published">採番済みのSnapshot。失敗時はdefaultです。</param>
        /// <returns>Camera ID、EntityId、草案の対応が一致して公開できた場合はtrueです。</returns>
        public static bool Publish(
            Camera camera,EntityId viewId,in Omni.Rendering.Radial.ViewSnapshot draft,
            out Omni.Rendering.Radial.ViewSnapshot published){
            published=default;
            EntityId cameraInstanceId;
            using(OmniPerformanceMarkers.RadialViewPublishIdentity.Auto()){
                cameraInstanceId=camera==null?EntityId.None:camera.GetEntityId();
            }
            EntityId expectedViewId=cameraInstanceId;
            bool invalid;
            using(OmniPerformanceMarkers.RadialViewPublishValidation.Auto()){
                invalid=camera==null||viewId==EntityId.None||cameraInstanceId==EntityId.None||
                    viewId!=expectedViewId||
                    !draft.HasRegistryIdentity||draft.ViewId!=viewId||
                    draft.CameraInstanceId!=cameraInstanceId;
            }
            if(invalid){
                return false;
            }

            int frameIndex=Time.frameCount;
            lock(s_Gate){
                ulong viewKey;
                ulong cameraKey;
                using(OmniPerformanceMarkers.RadialViewPublishKeys.Auto()){
                    viewKey=EntityId.ToULong(viewId);
                    cameraKey=EntityId.ToULong(cameraInstanceId);
                }
                bool hasExistingEntry;
                Entry entry;
                using(OmniPerformanceMarkers.RadialViewPublishLookup.Auto()){
                    hasExistingEntry=
                        s_EntriesByViewKey.TryGetValue(viewKey,out entry);
                }
                if(!hasExistingEntry){
                    // 同じCameraの毎描画では弱参照を走査しません。新規Camera登録時だけ
                    // stale ownershipを掃除し、Scene unload／明示Pruneと合わせて寿命を閉じます。
                    PruneDestroyedCamerasLocked();
                }
                using(OmniPerformanceMarkers.RadialViewPublishLookup.Auto()){
                    if(s_ViewKeyByCameraId.TryGetValue(cameraKey,out ulong previousViewKey)&&
                        previousViewKey!=viewKey){
                        s_EntriesByViewKey.Remove(previousViewKey);
                    }
                }

                using(OmniPerformanceMarkers.RadialViewPublishSnapshot.Auto()){
                    published=draft.WithFrameRevision(NextFrameRevision(),frameIndex);
                    if(hasExistingEntry){
                        entry.Update(in published);
                    }else{
                        s_EntriesByViewKey.Add(viewKey,new Entry(camera,in published));
                        s_EntryCreationCount++;
                    }
                }
                using(OmniPerformanceMarkers.RadialViewPublishCommit.Auto()){
                    s_ViewKeyByCameraId[cameraKey]=viewKey;
                    Volatile.Write(ref s_CurrentUnityFrameIndex,frameIndex);
                    OmniRenderCacheCoherency.Invalidate(
                        OmniRenderCacheDomain.View,
                        OmniRenderCacheChangeReason.ViewPublished);
                }
                return true;
            }
        }

        /// <summary>
        /// CameraのEntityIdと明示的なrevisionに一致するSnapshotを取得します。
        /// </summary>
        /// <param name="cameraInstanceId">Camera.GetEntityId()の値です。Noneは無効です。</param>
        /// <param name="frameRevision">公開時に返されたrevisionです。0は無効です。</param>
        /// <param name="snapshot">一致時のSnapshot。失敗時はdefaultです。</param>
        /// <returns>カメラとrevisionが完全一致した場合はtrueです。</returns>
        public static bool TryGetCamera(
            EntityId cameraInstanceId,ulong frameRevision,out Omni.Rendering.Radial.ViewSnapshot snapshot){
            snapshot=default;
            if(cameraInstanceId==EntityId.None||frameRevision==0UL){
                return false;
            }

            lock(s_Gate){
                ulong cameraKey=EntityId.ToULong(cameraInstanceId);
                if(!s_ViewKeyByCameraId.TryGetValue(cameraKey,out ulong viewKey)||
                    !s_EntriesByViewKey.TryGetValue(viewKey,out Entry entry)||
                    !entry.Snapshot.MatchesCamera(cameraInstanceId,frameRevision)){
                    return false;
                }

                snapshot=entry.Snapshot;
                return true;
            }
        }

        /// <summary>
        /// Unity 6000のviewIDと明示的なrevisionに一致するSnapshotを取得します。
        /// </summary>
        /// <param name="viewId">BRG callbackの<see cref="EntityId"/>です。Noneは無効です。</param>
        /// <param name="frameRevision">公開時に返されたrevisionです。0は無効です。</param>
        /// <param name="snapshot">一致時のSnapshot。失敗時はdefaultです。</param>
        /// <returns>viewIDとrevisionが完全一致した場合はtrueです。</returns>
        public static bool TryGet(
            EntityId viewId,ulong frameRevision,out Omni.Rendering.Radial.ViewSnapshot snapshot){
            if(viewId==EntityId.None){
                snapshot=default;
                return false;
            }

            return TryGet(EntityId.ToULong(viewId),frameRevision,out snapshot);
        }

        /// <summary>
        /// 正規化済みview keyと明示的なrevisionに一致するSnapshotを取得します。
        /// Jobの事前入力検証で使用します。
        /// </summary>
        /// <param name="viewKey">EntityId.ToULongで正規化したview keyです。0は無効です。</param>
        /// <param name="frameRevision">公開時に返されたrevisionです。0は無効です。</param>
        /// <param name="snapshot">一致時のSnapshot。失敗時はdefaultです。</param>
        /// <returns>view keyとrevisionが完全一致した場合はtrueです。</returns>
        public static bool TryGet(
            ulong viewKey,ulong frameRevision,out Omni.Rendering.Radial.ViewSnapshot snapshot){
            snapshot=default;
            if(viewKey==0UL||frameRevision==0UL){
                return false;
            }

            lock(s_Gate){
                if(!s_EntriesByViewKey.TryGetValue(viewKey,out Entry entry)||
                    !entry.Snapshot.MatchesViewKey(viewKey,frameRevision)){
                    return false;
                }

                snapshot=entry.Snapshot;
                return true;
            }
        }

        /// <summary>
        /// 現在のUnityフレームに公開されたviewID用Snapshotを取得します。
        /// BRG callbackの<c>context.viewID.GetEntityId()</c>から呼び、前フレームの
        /// staleな状態ならfalseを返して描画側をfail-openにします。
        /// </summary>
        /// <param name="viewId">BRG callbackが渡すEntityId。Noneは無効です。</param>
        /// <param name="snapshot">現フレームのSnapshot。失敗時はdefaultです。</param>
        /// <returns>現フレームのCamera Snapshotを安全に取得できた場合はtrueです。</returns>
        public static bool TryGetCurrent(EntityId viewId,out Omni.Rendering.Radial.ViewSnapshot snapshot){
            if(viewId==EntityId.None){
                snapshot=default;
                return false;
            }

            return TryGetCurrent(EntityId.ToULong(viewId),out snapshot);
        }

        /// <summary>
        /// 現在のUnityフレームに公開された正規化view key用Snapshotを取得します。
        /// </summary>
        /// <param name="viewKey">EntityId.ToULongで正規化したview keyです。0は無効です。</param>
        /// <param name="snapshot">現フレームのSnapshot。失敗時はdefaultです。</param>
        /// <returns>現フレームのSnapshotを安全に取得できた場合はtrueです。</returns>
        public static bool TryGetCurrent(ulong viewKey,out Omni.Rendering.Radial.ViewSnapshot snapshot){
            snapshot=default;
            if(viewKey==0UL){
                return false;
            }

            int currentFrameIndex=Volatile.Read(ref s_CurrentUnityFrameIndex);
            lock(s_Gate){
                if(!s_EntriesByViewKey.TryGetValue(viewKey,out Entry entry)||
                    entry.Snapshot.UnityFrameIndex!=currentFrameIndex){
                    return false;
                }

                snapshot=entry.Snapshot;
                return true;
            }
        }

        /// <summary>
        /// 指定viewIDの最新Snapshotを取得します。診断用途専用であり、BRG callbackは
        /// stale防止のため<see cref="TryGetCurrent(EntityId,out Omni.Rendering.Radial.ViewSnapshot)"/>を使います。
        /// </summary>
        /// <param name="viewId">参照したいCameraのEntityIdです。</param>
        /// <param name="snapshot">登録済みの最新Snapshot。失敗時はdefaultです。</param>
        /// <returns>登録済みのSnapshotがある場合はtrueです。</returns>
        public static bool TryGetLatest(EntityId viewId,out Omni.Rendering.Radial.ViewSnapshot snapshot){
            snapshot=default;
            if(viewId==EntityId.None){
                return false;
            }

            ulong viewKey=EntityId.ToULong(viewId);
            lock(s_Gate){
                if(!s_EntriesByViewKey.TryGetValue(viewKey,out Entry entry)){
                    return false;
                }

                snapshot=entry.Snapshot;
                return true;
            }
        }

        /// <summary>
        /// 指定viewIDのSnapshotを破棄します。カメラ破棄通知を持つ所有者が使う補助入口です。
        /// </summary>
        /// <param name="viewId">破棄対象のEntityId。Noneなら何もしません。</param>
        public static void Remove(EntityId viewId){
            if(viewId==EntityId.None){
                return;
            }

            ulong viewKey=EntityId.ToULong(viewId);
            lock(s_Gate){
                RemoveViewKeyLocked(viewKey);
            }
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.View,
                OmniRenderCacheChangeReason.ViewRemoved);
        }

        /// <summary>
        /// 破棄済みカメラを弱参照から検出して除去します。メインスレッドのカメラ準備または
        /// テストの後始末で呼びます。BRG worker callbackからは呼びません。
        /// </summary>
        /// <returns>削除したSnapshot数です。</returns>
        public static int PruneDestroyedCameras(){
            lock(s_Gate){
                int removed=PruneDestroyedCamerasLocked();
                if(removed>0){
                    OmniRenderCacheCoherency.Invalidate(
                        OmniRenderCacheDomain.View,
                        OmniRenderCacheChangeReason.ViewRemoved);
                }

                return removed;
            }
        }

        /// <summary>
        /// 全Snapshotを破棄します。Scene unload、domain reload、テスト後始末で使います。
        /// revisionは単調性を保つためリセットしません。
        /// </summary>
        public static void ClearAll(){
            lock(s_Gate){
                s_EntriesByViewKey.Clear();
                s_ViewKeyByCameraId.Clear();
                s_StaleViewKeys.Clear();
                s_EntryCreationCount=0;
                Volatile.Write(ref s_CurrentUnityFrameIndex,-1);
            }
            OmniRenderCacheCoherency.Invalidate(
                OmniRenderCacheDomain.View,
                OmniRenderCacheChangeReason.ViewRemoved);
        }

        private static ulong NextFrameRevision(){
            if(s_NextFrameRevision==ulong.MaxValue){
                s_NextFrameRevision=1UL;
            }else{
                s_NextFrameRevision++;
            }

            return s_NextFrameRevision;
        }

        private static int PruneDestroyedCamerasLocked(){
            s_StaleViewKeys.Clear();
            foreach(KeyValuePair<ulong,Entry> pair in s_EntriesByViewKey){
                if(!pair.Value.IsOwnerAlive()){
                    s_StaleViewKeys.Add(pair.Key);
                }
            }

            for(int i=0;i<s_StaleViewKeys.Count;i++){
                RemoveViewKeyLocked(s_StaleViewKeys[i]);
            }

            int removedCount=s_StaleViewKeys.Count;
            s_StaleViewKeys.Clear();
            return removedCount;
        }

        private static void RemoveViewKeyLocked(ulong viewKey){
            if(!s_EntriesByViewKey.Remove(viewKey,out Entry entry)){
                return;
            }

            ulong cameraKey=EntityId.ToULong(entry.Snapshot.CameraInstanceId);
            if(s_ViewKeyByCameraId.TryGetValue(cameraKey,out ulong mappedViewKey)&&
                mappedViewKey==viewKey){
                s_ViewKeyByCameraId.Remove(cameraKey);
            }
        }
    }
}
