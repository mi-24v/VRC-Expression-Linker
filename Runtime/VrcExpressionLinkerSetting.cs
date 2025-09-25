using System.Collections.Generic;
using UnityEngine;

namespace miwpayou0808.VrcExpressionLinker
{
    [System.Serializable]
    public class ExpressionMenuLink
    {
        [Tooltip("Animation Clip")] public AnimationClip animationClip;
        [Tooltip("Menu name")] public string menuName;

        // 自動採番した int 値。Inspectorには出さない
        [SerializeField, HideInInspector] private int _value;
        public int Value => _value; // 読み取り専用公開

        // Editorからだけ書き込みたいので internal setter を用意
        internal void SetValue(int v) => _value = v;
    }

    [CreateAssetMenu(menuName = "VRC Expression Linker/ExpressionLinkerSetting")]
    public class VrcExpressionLinkerSetting : ScriptableObject
    {
        [Header("Link Targets")] public List<ExpressionMenuLink> expressionMenuLinks = new();

        [Tooltip("parameter name (empty if auto generating)")]
        public string expressionParameterName;

        [Tooltip("initial value")] public int defaultValue = 0;

        [Header("Generate Target")] [Tooltip("Object for generating MA Menu Items")]
        public GameObject maAttachTarget;

        [Tooltip("target controller")] [SerializeField]
        private RuntimeAnimatorController targetController;

        [SerializeField, HideInInspector] private string targetControllerGuid; // 復元用

        public RuntimeAnimatorController TargetController => targetController;

#if UNITY_EDITOR
        // Editor時のみ AnimatorController を解決
        public UnityEditor.Animations.AnimatorController ResolveAnimatorController()
        {
            // ① 直接キャスト（通常の AnimatorController のとき）
            var ac = targetController as UnityEditor.Animations.AnimatorController;
            if (ac != null) return ac;

            // ② AnimatorOverrideController の場合、ベースを辿る
            if (targetController is AnimatorOverrideController aoc)
            {
                var baseCtrl = aoc.runtimeAnimatorController as UnityEditor.Animations.AnimatorController;
                if (baseCtrl != null) return baseCtrl;
            }

            // ③ GUID から再ロード（再起動後などでも安定）
            if (!string.IsNullOrEmpty(targetControllerGuid))
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(targetControllerGuid);
                var fromGuid = UnityEditor.AssetDatabase
                    .LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(path);
                if (fromGuid != null) return fromGuid;
            }

            // ④ 最後の手段：現在の参照のパスからロード
            var p = UnityEditor.AssetDatabase.GetAssetPath(targetController);
            if (string.IsNullOrEmpty(p)) return null;
            var ac2 = UnityEditor.AssetDatabase
                .LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(p);
            return ac2 != null ? ac2 : null;
        }

        private void OnValidate()
        {
            if (targetController == null) return;
            var path = UnityEditor.AssetDatabase.GetAssetPath(targetController);
            targetControllerGuid = UnityEditor.AssetDatabase.AssetPathToGUID(path);
        }
#endif
        public void SetTargetController(RuntimeAnimatorController ctrl) => targetController = ctrl;

        [Header("Options")] public bool createAnimatorLayerIfMissing = true;
        public string animatorLayerName = "VRCExpressionsLinker_Auto";
    }
}