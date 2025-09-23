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
        [Header("Link Targets")]
        public List<ExpressionMenuLink> expressionMenuLinks = new();

        [Tooltip("parameter name (empty if auto generating)")]
        public string expressionParameterName;
        
        [Tooltip("initial value")]
        public int defaultValue;

        [Header("Options")] public bool createAnimatorLayerIfMissing = true;
        public string animatorLayerName = "VRCExpressionsLinker_Auto";
    }
}