using System;
using System.Reflection;
using Omni.Editor.SceneViewNavigation;
using Unity.Collections;
using Unity.Entities;
using Unity.Hierarchy;
using UnityEditor;
using UnityEngine;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>
    /// Unity標準のEntitySelectionProxyを、OmniのLogicalホイール焦点へ接続します。
    /// </summary>
    /// <remarks>
    /// Proxy型はUnity.Entities.Editor内のinternal型なので、公開されているWorld／Entity
    /// propertyだけを反射します。候補探索は行わず、Unityが実ジオメトリから選んだ1 Entityを
    /// EntityManagerからO(1)で解決します。
    /// </remarks>
    [InitializeOnLoad]
    internal static class DotsRadialEntityNavigationBridge
    {
        private readonly struct DotsEntitySelectionIdentity : IEquatable<DotsEntitySelectionIdentity>
        {
            private readonly World m_World;
            private readonly Entity m_Entity;

            internal DotsEntitySelectionIdentity(World world, Entity entity)
            {
                m_World = world;
                m_Entity = entity;
            }

            public bool Equals(DotsEntitySelectionIdentity other) =>
                ReferenceEquals(m_World, other.m_World) && m_Entity.Equals(other.m_Entity);

            public override bool Equals(object obj) =>
                obj is DotsEntitySelectionIdentity other && Equals(other);

            public override int GetHashCode() =>
                HashCode.Combine(m_World, m_Entity);
        }

        private enum DotsSelectionEntityResolution
        {
            Unavailable,
            NotOwned,
            Resolved,
        }

        private const string ProxyTypeName = "Unity.Entities.Editor.EntitySelectionProxy";
        private const string ProxyAssemblyName = "Unity.Entities.Editor";
        private const string HierarchyHandlerTypeName =
            "Unity.Entities.Editor.HierarchyEntityHandler";

        private static Type s_ProxyType;
        private static PropertyInfo s_WorldProperty;
        private static PropertyInfo s_EntityProperty;
        private static PropertyInfo s_ExistsProperty;
        private static Type s_HierarchyHandlerType;
        private static MethodInfo s_GetHierarchyNodeMethod;
        private static FieldInfo s_EntityToWorldField;
        private static bool s_ProxyContractUnavailableReported;
        private static bool s_HierarchyContractUnavailableReported;

        static DotsRadialEntityNavigationBridge()
        {
            _ = OmniNavigationSelectionTargetRegistry.Register(TryResolveTarget);
            _ = OmniNavigationSelectionTargetRegistry.RegisterHierarchyNodeResolver(
                TryResolveHierarchyNode);
            _ = OmniNavigationSelectionTargetRegistry.RegisterStableIdentityResolver(
                TryResolveStableIdentity);
        }

        private static bool TryResolveStableIdentity(
            UnityEngine.Object selected,
            out object identity)
        {
            identity = null;
            if (!IsEntitySelectionProxy(selected) ||
                ResolveDotsSelectionEntity(selected, out World world, out Entity entity) !=
                DotsSelectionEntityResolution.Resolved)
            {
                return false;
            }

            identity = new DotsEntitySelectionIdentity(world, entity);
            return true;
        }

        private static OmniNavigationSelectionTargetResolution TryResolveTarget(
            SceneView sceneView,
            UnityEngine.Object selected,
            out OmniNavigationTarget target)
        {
            target = default;
            if (!IsEntitySelectionProxy(selected))
            {
                return OmniNavigationSelectionTargetResolution.NotHandled;
            }

            if (ResolveDotsSelectionEntity(selected, out World world, out Entity entity) !=
                DotsSelectionEntityResolution.Resolved)
            {
                // Standard表示でも、破棄済みWorldやサンプル外Entityを所有済みとして
                // Unityへ委譲してはいけません。Hierarchyダブルクリックの遅延処理も
                // この生存確認を共有します。
                return OmniNavigationSelectionTargetResolution.NotHandled;
            }

            if (!TryResolveSelection(
                    world,
                    entity,
                    out Omni.Logical.Position3 position,
                    out Omni.Logical.Scalar diameter))
            {
                return OmniNavigationSelectionTargetResolution.NotHandled;
            }

            // Standardでも選択された実EntityのLogical poseを返します。Scene Viewの
            // 有限culling proxyから位置を逆算すると、Frame Selectedが対象外を向くためです。
            // 製品側の共通フォーカスはこの値から有限なScene pivotを導出します。
            target = new OmniNavigationTarget(in position, in diameter);
            return OmniNavigationSelectionTargetResolution.Resolved;
        }

        private static OmniHierarchySelectionNodeResolution TryResolveHierarchyNode(
            UnityEngine.Object selected,
            HierarchyView view,
            out HierarchyNode node)
        {
            node = HierarchyNode.Null;
            if (!IsEntitySelectionProxy(selected))
            {
                return OmniHierarchySelectionNodeResolution.NotHandled;
            }

            if (view == null)
            {
                return OmniHierarchySelectionNodeResolution.Unavailable;
            }

            DotsSelectionEntityResolution selectionResolution =
                ResolveDotsSelectionEntity(selected, out World world, out Entity entity);
            if (selectionResolution == DotsSelectionEntityResolution.NotOwned)
            {
                return OmniHierarchySelectionNodeResolution.NotHandled;
            }

            if (selectionResolution != DotsSelectionEntityResolution.Resolved)
            {
                return OmniHierarchySelectionNodeResolution.Unavailable;
            }

            try
            {
                EntityManager manager = world.EntityManager;
                if (!manager.Exists(entity))
                {
                    return OmniHierarchySelectionNodeResolution.Unavailable;
                }

                Hierarchy hierarchy = view.Source;
                if (hierarchy == null || !hierarchy.IsCreated)
                {
                    return OmniHierarchySelectionNodeResolution.Unavailable;
                }

                HierarchyNodeTypeHandlerBase handler =
                    hierarchy.GetNodeTypeHandlerBase(nameof(Entity));
                if (handler == null)
                {
                    // View初期化中やEntity handlerを持たないStageでは、次の選択変更に委ねます。
                    return OmniHierarchySelectionNodeResolution.Unavailable;
                }

                if (!TryEnsureHierarchyHandlerMetadata(handler.GetType()))
                {
                    ReportHierarchyContractUnavailable(handler.GetType());
                    return OmniHierarchySelectionNodeResolution.Unavailable;
                }

                object resolved = s_GetHierarchyNodeMethod.Invoke(
                    handler, new object[] { entity });
                if (!world.IsCreated || !manager.Exists(entity) ||
                    resolved is not HierarchyNode resolvedNode ||
                    resolvedNode == HierarchyNode.Null ||
                    !hierarchy.Exists(in resolvedNode))
                {
                    return OmniHierarchySelectionNodeResolution.Unavailable;
                }

                // Entities 1.4のGetNodeはEntityのみをキーにします。同じIndex/Versionが
                // 別Worldに存在すると別の行を返し得るため、handler自身の所属Worldも照合します。
                if (s_EntityToWorldField.GetValue(handler) is not
                        NativeHashMap<Entity, ulong> entityToWorld ||
                    !entityToWorld.IsCreated ||
                    !entityToWorld.TryGetValue(entity, out ulong sequenceNumber) ||
                    sequenceNumber != world.SequenceNumber)
                {
                    return OmniHierarchySelectionNodeResolution.Unavailable;
                }

                node = resolvedNode;
                return OmniHierarchySelectionNodeResolution.Resolved;
            }
            catch (TargetInvocationException)
            {
                return OmniHierarchySelectionNodeResolution.Unavailable;
            }
            catch (ObjectDisposedException)
            {
                return OmniHierarchySelectionNodeResolution.Unavailable;
            }
            catch (InvalidOperationException)
            {
                return OmniHierarchySelectionNodeResolution.Unavailable;
            }
            catch (ArgumentException)
            {
                return OmniHierarchySelectionNodeResolution.Unavailable;
            }
            catch (MemberAccessException)
            {
                ReportHierarchyContractUnavailable(s_HierarchyHandlerType);
                return OmniHierarchySelectionNodeResolution.Unavailable;
            }
        }

        /// <summary>選択済みDOTS EntityのLogical中心と全直径を解決します。</summary>
        internal static bool TryResolveSelection(
            UnityEngine.Object selected,
            out Omni.Logical.Position3 position,
            out Omni.Logical.Scalar diameter)
        {
            position = Omni.Logical.Position3.Zero;
            diameter = Omni.Logical.Scalar.Zero;
            if (!IsEntitySelectionProxy(selected))
            {
                return false;
            }

            if (ResolveDotsSelectionEntity(selected, out World world, out Entity entity) !=
                DotsSelectionEntityResolution.Resolved)
            {
                return false;
            }

            return TryResolveSelection(world, entity, out position, out diameter);
        }

        private static bool TryResolveSelection(
            World world,
            Entity entity,
            out Omni.Logical.Position3 position,
            out Omni.Logical.Scalar diameter)
        {
            position = Omni.Logical.Position3.Zero;
            diameter = Omni.Logical.Scalar.Zero;

            try
            {
                EntityManager manager = world.EntityManager;
                DotsRadialLogicalBounds bounds =
                    manager.GetComponentData<DotsRadialLogicalBounds>(entity);
                if (!Omni.Logical.Scalar.TryFromFloat(bounds.Diameter, out diameter) ||
                    diameter <= Omni.Logical.Scalar.Zero)
                {
                    diameter = Omni.Logical.Scalar.Zero;
                    return false;
                }

                position = manager.GetComponentData<DotsRadialLogicalPose>(entity).Position;
                return true;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                // World切替直後の古いproxyは範囲外Entity IDを保持し得ます。Unity側の
                // Exists確認後でも状態が変わるため、resolver全体を無効化せずMissにします。
                return false;
            }
        }

        private static DotsSelectionEntityResolution ResolveDotsSelectionEntity(
            UnityEngine.Object selected,
            out World world,
            out Entity entity)
        {
            world = null;
            entity = default;
            if (!TryGetSelectionEntity(selected, out World resolvedWorld, out Entity resolvedEntity))
            {
                return DotsSelectionEntityResolution.Unavailable;
            }

            try
            {
                EntityManager manager = resolvedWorld.EntityManager;
                if (!manager.HasComponent<DotsRadialLogicalPose>(resolvedEntity) ||
                    !manager.HasComponent<DotsRadialLogicalBounds>(resolvedEntity))
                {
                    // Developmentサンプル外の一般Entityは所有せず、別adapterへ委ねます。
                    return DotsSelectionEntityResolution.NotOwned;
                }

                world = resolvedWorld;
                entity = resolvedEntity;
                return DotsSelectionEntityResolution.Resolved;
            }
            catch (ObjectDisposedException)
            {
                return DotsSelectionEntityResolution.Unavailable;
            }
            catch (InvalidOperationException)
            {
                return DotsSelectionEntityResolution.Unavailable;
            }
            catch (ArgumentException)
            {
                return DotsSelectionEntityResolution.Unavailable;
            }
        }

        /// <summary>
        /// 製品側の登録境界を通して選択対象を解決します。サンプル回帰テスト専用です。
        /// </summary>
        internal static bool TryResolveRegisteredSelection(
            UnityEngine.Object selected,
            out Omni.Logical.Position3 position,
            out Omni.Logical.Scalar diameter)
        {
            position = Omni.Logical.Position3.Zero;
            diameter = Omni.Logical.Scalar.Zero;
            if (!OmniApproachDriver.TryResolveNavigationTarget(
                    selected, out OmniNavigationTarget target))
            {
                return false;
            }

            position = target.Position;
            diameter = target.Diameter;
            return true;
        }

        /// <summary>
        /// 指定Scene Viewで登録済みAdapterが現在も選択を所有するかを返します。
        /// Standard表示のUnity委譲とRadial表示のLogical解決をともに所有済みと数えます。
        /// </summary>
        internal static bool IsRegisteredSelectionOwned(
            SceneView sceneView,
            UnityEngine.Object selected)
        {
            return OmniApproachDriver.ResolveNavigationTarget(
                       sceneView, selected, out OmniNavigationTarget _) !=
                   OmniNavigationSelectionTargetResolution.NotHandled;
        }

        /// <summary>
        /// 選択済みDOTS Entityを指定した標準Hierarchy Viewのnodeへ解決します。
        /// サンプル回帰テストから製品登録境界を確認するための入口です。
        /// </summary>
        /// <param name="selected">Unity標準のEntitySelectionProxy。</param>
        /// <param name="view">Entity handlerを所有する標準Hierarchy View。</param>
        /// <param name="node">解決されたEntity node。</param>
        /// <returns>有効なnodeをO(1)で解決できた場合はtrue。</returns>
        internal static bool TryResolveRegisteredHierarchyNode(
            UnityEngine.Object selected,
            HierarchyView view,
            out HierarchyNode node)
        {
            return OmniNavigationSelectionTargetRegistry.ResolveHierarchyNode(
                       selected, view, out node) ==
                   OmniHierarchySelectionNodeResolution.Resolved;
        }

        /// <summary>
        /// 現在のEntities packageが、限定Reflection契約を満たすか確認します。
        /// </summary>
        /// <param name="handlerType">HierarchyEntityHandler候補の型。</param>
        /// <returns>internal GetNode(Entity)を厳密に特定できる場合はtrue。</returns>
        internal static bool HierarchyHandlerContractMatches(Type handlerType)
        {
            return TryEnsureHierarchyHandlerMetadata(handlerType);
        }

        /// <summary>
        /// 現在のEntities packageが、EntitySelectionProxyの公開Reflection契約を満たすか確認します。
        /// </summary>
        internal static bool ProxyContractMatches(Type proxyType)
        {
            return TryEnsureProxyMetadata(proxyType);
        }

        private static bool IsEntitySelectionProxy(UnityEngine.Object selected)
        {
            if (selected == null)
            {
                return false;
            }

            Type type = selected.GetType();
            return type.FullName == ProxyTypeName &&
                   type.Assembly.GetName().Name == ProxyAssemblyName;
        }

        private static bool TryEnsureProxyMetadata(Type type)
        {
            if (type == null ||
                type.FullName != ProxyTypeName ||
                type.Assembly.GetName().Name != ProxyAssemblyName ||
                !typeof(ScriptableObject).IsAssignableFrom(type))
            {
                return false;
            }

            if (s_ProxyType == type && s_WorldProperty != null &&
                s_EntityProperty != null && s_ExistsProperty != null)
            {
                return true;
            }

            PropertyInfo world = type.GetProperty(
                "World", BindingFlags.Instance | BindingFlags.Public);
            PropertyInfo entity = type.GetProperty(
                "Entity", BindingFlags.Instance | BindingFlags.Public);
            PropertyInfo exists = type.GetProperty(
                "Exists", BindingFlags.Instance | BindingFlags.Public);
            if (!IsReadableInstanceProperty(world, type, typeof(World)) ||
                !IsReadableInstanceProperty(entity, type, typeof(Entity)) ||
                !IsReadableInstanceProperty(exists, type, typeof(bool)))
            {
                return false;
            }

            s_ProxyType = type;
            s_WorldProperty = world;
            s_EntityProperty = entity;
            s_ExistsProperty = exists;
            return true;
        }

        private static bool IsReadableInstanceProperty(
            PropertyInfo property,
            Type declaringType,
            Type propertyType)
        {
            MethodInfo getter = property?.GetGetMethod(nonPublic: false);
            return property != null &&
                   property.DeclaringType == declaringType &&
                   property.PropertyType == propertyType &&
                   property.GetIndexParameters().Length == 0 &&
                   getter != null &&
                   !getter.IsStatic &&
                   getter.ReturnType == propertyType &&
                   getter.GetParameters().Length == 0;
        }

        private static bool TryEnsureHierarchyHandlerMetadata(Type type)
        {
            if (type == null || type.FullName != HierarchyHandlerTypeName)
            {
                return false;
            }

            if (s_HierarchyHandlerType == type && s_GetHierarchyNodeMethod != null &&
                s_EntityToWorldField != null)
            {
                return true;
            }

            MethodInfo getNode = type.GetMethod(
                "GetNode",
                BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(Entity) },
                modifiers: null);
            FieldInfo entityToWorld = type.GetField(
                "m_EntityToWorld", BindingFlags.Instance | BindingFlags.NonPublic);
            ParameterInfo[] parameters = getNode?.GetParameters();
            if (getNode == null ||
                getNode.DeclaringType != type ||
                getNode.IsStatic ||
                getNode.IsGenericMethod ||
                getNode.ReturnType != typeof(HierarchyNode) ||
                parameters == null || parameters.Length != 1 ||
                parameters[0].ParameterType != typeof(Entity) ||
                parameters[0].IsOut ||
                entityToWorld == null ||
                entityToWorld.DeclaringType != type ||
                entityToWorld.IsStatic ||
                entityToWorld.FieldType != typeof(NativeHashMap<Entity, ulong>))
            {
                return false;
            }

            s_HierarchyHandlerType = type;
            s_GetHierarchyNodeMethod = getNode;
            s_EntityToWorldField = entityToWorld;
            return true;
        }

        private static void ReportHierarchyContractUnavailable(Type handlerType)
        {
            if (s_HierarchyContractUnavailableReported)
            {
                return;
            }

            s_HierarchyContractUnavailableReported = true;
            string actual = handlerType?.FullName ?? "<missing>";
            Debug.LogWarning(
                $"[DotsRadial] {HierarchyHandlerTypeName}のnode／World契約を" +
                $"確認できないためHierarchy逆同期をFail Closedしました。actual={actual}");
        }

        private static void ReportProxyContractUnavailable(Type proxyType)
        {
            if (s_ProxyContractUnavailableReported)
            {
                return;
            }

            s_ProxyContractUnavailableReported = true;
            string actual = proxyType?.AssemblyQualifiedName ?? "<missing>";
            Debug.LogWarning(
                $"[DotsRadial] {ProxyTypeName} のWorld／Entity／Exists契約を" +
                $"確認できないためEntity選択連携をFail Closedしました。actual={actual}");
        }

        private static bool TryGetSelectionEntity(
            UnityEngine.Object selected,
            out World world,
            out Entity entity)
        {
            world = null;
            entity = default;
            try
            {
                Type proxyType = selected.GetType();
                if (!TryEnsureProxyMetadata(proxyType))
                {
                    ReportProxyContractUnavailable(proxyType);
                    return false;
                }

                // EntitySelectionProxy.ExistsはEntities EditorのSafeExistsを通り、負値や
                // capacity外のIndexをEntityManager.Existsへ渡す前に除外します。
                if (s_ExistsProperty.GetValue(selected) is not bool exists || !exists ||
                    s_WorldProperty.GetValue(selected) is not World resolvedWorld ||
                    !resolvedWorld.IsCreated ||
                    s_EntityProperty.GetValue(selected) is not Entity resolvedEntity ||
                    !resolvedWorld.EntityManager.Exists(resolvedEntity))
                {
                    return false;
                }

                world = resolvedWorld;
                entity = resolvedEntity;
                return true;
            }
            catch (TargetInvocationException)
            {
                return false;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
