#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using AnimatorAsCode.V1;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace miwpayou0808.VrcExpressionLinker.Editor
{
    using RuntimeSetting = miwpayou0808.VrcExpressionLinker.VrcExpressionLinkerSetting;
    using RuntimeLink = miwpayou0808.VrcExpressionLinker.ExpressionMenuLink;

    [CustomEditor(typeof(RuntimeSetting))]
    public class VrcExpressionLinkerSettingEditor : UnityEditor.Editor
    {
        bool _showPreview;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var setting = (RuntimeSetting)target;

            EditorGUILayout.Space();

            if (GUILayout.Button("1) 値を自動採番（ハッシュ）して保存"))
            {
                Undo.RecordObject(setting, "Auto-assign values");
                IntValueAllocator.EnsureValues(setting);
                EditorUtility.DisplayDialog("OK", "未割当の要素に値を採番しました。", "OK");
            }

            _showPreview = EditorGUILayout.Foldout(_showPreview, "割当済み値（read-only）");
            if (_showPreview)
            {
                EditorGUI.indentLevel++;
                foreach (var l in setting.expressionMenuLinks)
                {
                    EditorGUILayout.BeginHorizontal();
                    EditorGUILayout.ObjectField(l.animationClip, typeof(AnimationClip), false);
                    EditorGUILayout.LabelField(l.menuName ?? "(no name)");
                    EditorGUILayout.IntField("Value", l.Value);
                    EditorGUILayout.EndHorizontal();
                }

                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(setting.TargetController == null || setting.maAttachTarget == null))
            {
                if (GUILayout.Button("2) 生成：Animatorレイヤー＋MA MenuItem/Parameters（指定先に作成）"))
                {
                    GenerateAll(setting);
                }
            }

            EditorGUILayout.HelpBox(
                "・レイヤーは Setting.targetController に作成\n" +
                "・MA MenuItem/Parameters は Setting.maAttachTarget に付与\n" +
                "・MA Parameters は Intのparamだけを保持（既存は上書き）",
                MessageType.Info);
        }

        private void GenerateAll(RuntimeSetting setting)
        {
            // 必須チェック
            if (setting.TargetController == null)
            {
                Fail("targetController を指定してください。");
                return;
            }

            if (setting.maAttachTarget == null)
            {
                Fail("maAttachTarget を指定してください。");
                return;
            }

            // 値割当（未割当のみ）
            IntValueAllocator.EnsureValues(setting);

            // paramName 決定
            bool autoCreated = false;
            var paramName = setting.expressionParameterName;
            if (string.IsNullOrWhiteSpace(paramName))
            {
                paramName = NameUtil.MakeAutoParam("vrcmaexpr", 8);
                setting.expressionParameterName = paramName;
                autoCreated = true;
                EditorUtility.SetDirty(setting);
            }

            var targetController = setting.ResolveAnimatorController();
            
            // 1) AnimatorController にレイヤー生成（Int == Value 遷移）
            SetupAnimatorLayer_Int_AAC(targetController, setting, paramName);

            // 2) maAttachTarget に MA Parameters（そのInt一発だけ）／MenuItem（各値項目）を付与
            EnsureMAParameters_OnlyInt(setting.maAttachTarget, paramName, isSaved: true);
            ScaffoldMenuItems_SetInt(setting.maAttachTarget, paramName, setting.expressionMenuLinks);

            EditorUtility.DisplayDialog("VRC Expression Linker",
                $"OK: Controller '{targetController.name}' にレイヤー生成、\n" +
                $"    '{setting.maAttachTarget.name}' に MA Parameters と MenuItem を作成しました。\n" +
                (autoCreated ? $"（param: {paramName} は自動生成）" : $"（param: {paramName} を使用）"),
                "OK");
        }

        /// <summary> Animator: 指定の AnimatorController に構築 </summary>
        private static void SetupAnimatorLayer_Int_AAC(AnimatorController ctrl, RuntimeSetting setting,
            string paramName)
        {
            if (ctrl == null)
            {
                Fail("AnimatorController が null");
                return;
            }

            if (setting.maAttachTarget == null)
            {
                Fail("maAttachTarget を指定してください。");
                return;
            }

            // 1) AAC を初期化（最小構成）
            //   - AnimatorRoot / DefaultValueRoot はアニメーションの相対パス解決に使われます
            //   - AssetContainer は生成アセットの置き場。ここでは SO 自体を入れておけば十分
            //   - UseWriteDefaults はプロジェクト方針に合わせて
            const bool UseWriteDefaults = false;
            var aac = AacV1.Create(new AacConfiguration
            {
                SystemName = "VRCExpressionLinker",
                AnimatorRoot = setting.maAttachTarget.transform,
                DefaultValueRoot = setting.maAttachTarget.transform,
                AssetKey = setting.GetInstanceID().ToString(), // 安定キー（任意で GUID 等に変更可）
                AssetContainer = setting,
                ContainerMode = AacConfiguration.Container.Everything,
                DefaultsProvider = new AacDefaultsProvider(UseWriteDefaults)
            }); // :contentReference[oaicite:1]{index=1}

            // 2) 既存の自動生成レイヤーを掃除（冪等性のため、同名は作り直し）
            var layerIndex = Array.FindIndex(ctrl.layers, l => l.name == setting.animatorLayerName);
            if (layerIndex >= 0)
            {
                ctrl.RemoveLayer(layerIndex);
            }

            // 3) 既存コントローラに新規レイヤーを追加
            //    CreateSupportingArbitraryControllerLayer は「既存コントローラにサポートレイヤーを作成」します
            var layer = aac.CreateSupportingArbitraryControllerLayer(ctrl,
                setting.animatorLayerName); // :contentReference[oaicite:2]{index=2}

            // 4) int パラメータ作成（同名があれば再利用）
            var p = layer.IntParameter(paramName); // :contentReference[oaicite:3]{index=3}

            // 5) デフォルト（Off）ステート
            var off = layer.NewState("Off"); // 既定で 1frame ダミー。表情用途なら無モーションでOK:contentReference[oaicite:4]{index=4}

            // 6) 値ごとのステート & 遷移
            foreach (var link in setting.expressionMenuLinks)
            {
                if (link == null || link.animationClip == null) continue;

                var st = layer.NewState($"Val_{link.Value}_{San(link.menuName)}")
                    // 既存 AnimationClip をそのまま割当
                    .WithAnimation(link
                        .animationClip); // クリップ差し替えAPI（Reference: WithAnimation）:contentReference[oaicite:5]{index=5}

                // Off -> On（param == 値）
                off.TransitionsTo(st)
                    .When(p.IsEqualTo(link.Value)); // :contentReference[oaicite:6]{index=6}

                // On -> Off（param != 値）
                st.TransitionsTo(off)
                    .When(p.IsNotEqualTo(link.Value)); // :contentReference[oaicite:7]{index=7}
            }
        }

        private static string San(string s)
        {
            if (string.IsNullOrEmpty(s)) return "Unnamed";
            var arr = s.Where(char.IsLetterOrDigit).ToArray();
            return arr.Length == 0 ? "Unnamed" : new string(arr);
        }

        // ---- MA Parameters: 指定のInt一本だけに“置き換え” ----
        private static void EnsureMAParameters_OnlyInt(GameObject target, string paramName, bool isSaved)
        {
            var t = GetTypeByName("ModularAvatarParameters");
            if (t == null)
            {
                Fail("ModularAvatarParameters 型が見つかりません（MA未導入？）。");
                return;
            }

            var comp = target.GetComponent(t) ?? target.AddComponent(t);
            var so = new SerializedObject(comp);
            var list = so.FindProperty("parameters");
            if (list == null || !list.isArray)
            {
                Fail("ModularAvatarParameters.parameters が見つかりません。");
                return;
            }

            // 一旦クリアして1件だけ入れる
            list.ClearArray();
            list.InsertArrayElementAtIndex(0);
            var e = list.GetArrayElementAtIndex(0);

            e.FindPropertyRelative("name")?.SetString(paramName);
            e.FindPropertyRelative("isSaved")?.SetBool(isSaved);

            var typeProp = e.FindPropertyRelative("valueType") ?? e.FindPropertyRelative("parameterType");
            if (typeProp != null && typeProp.propertyType == SerializedPropertyType.Enum)
                SetEnumByDisplay(typeProp, "Int");

            so.ApplyModifiedProperties();
        }

        // ---- MA MenuItem: 各 link.Value をセットするボタンを target に積む ----
        private static void ScaffoldMenuItems_SetInt(GameObject target, string paramName,
            List<RuntimeLink> expressionMenuLinks)
        {
            var t = GetTypeByName("ModularAvatarMenuItem");
            if (t == null)
            {
                Fail("ModularAvatarMenuItem 型が見つかりません。");
                return;
            }

            foreach (var link in expressionMenuLinks)
            {
                if (link == null || link.animationClip == null) continue;

                var comp = target.AddComponent(t);
                var so = new SerializedObject(comp);
                var ctl = so.FindProperty("control");
                if (ctl == null)
                {
                    so.Dispose();
                    continue;
                }

                // Button（押下で値セット）／名前は menuName をそのまま使用
                var typeProp = ctl.FindPropertyRelative("type");
                if (typeProp != null && typeProp.propertyType == SerializedPropertyType.Enum)
                    SetEnumByDisplay(typeProp, "Button");

                ctl.FindPropertyRelative("name")?.SetString(link.menuName ?? $"Val {link.Value}");

                var param = ctl.FindPropertyRelative("parameter");
                if (param != null)
                {
                    param.FindPropertyRelative("name")?.SetString(paramName);
                    // 値フィールドは実装差があるので代表的な名前を順に探す
                    (param.FindPropertyRelative("intValue") ??
                     param.FindPropertyRelative("value"))?.SetInt(link.Value);
                }

                so.ApplyModifiedProperties();
                so.Dispose();
            }
        }

        // ---- 汎用ユーティリティ ----

        private static Type GetTypeByName(string typeName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(typeName);
                if (t != null) return t;
                var tt = asm.GetTypes().FirstOrDefault(x => x.Name == typeName);
                if (tt != null) return tt;
            }

            return null;
        }

        private static void SetEnumByDisplay(SerializedProperty enumProp, string display)
        {
            var names = enumProp.enumDisplayNames;
            for (int i = 0; i < names.Length; i++)
                if (string.Equals(names[i], display, StringComparison.OrdinalIgnoreCase))
                {
                    enumProp.enumValueIndex = i;
                    return;
                }
        }

        private static void Fail(string msg)
        {
            EditorUtility.DisplayDialog("VRC Expression Linker", msg, "OK");
            Debug.LogError($"[VrcExpressionLinker] {msg}");
        }
    }

    // ---- 値の自動採番（ハッシュ＋線形プローブ） ----
    internal static class IntValueAllocator
    {
        const int Min = 1, Max = 9999;

        public static void EnsureValues(RuntimeSetting setting)
        {
            if (setting?.expressionMenuLinks == null) return;

            var used = new HashSet<int> { setting.defaultValue };
            foreach (var l in setting.expressionMenuLinks)
                if (l != null && l.Value != 0)
                    used.Add(l.Value);

            foreach (var l in setting.expressionMenuLinks)
            {
                if (l == null || l.Value != 0) continue;

                var cand = StableCandidate(l);
                var assigned = NextFree(cand, used);
                l.SetValue(assigned);
                used.Add(assigned);
            }

            EditorUtility.SetDirty(setting);
        }

        private static int StableCandidate(RuntimeLink l)
        {
            string guid = "";
            if (l.animationClip)
            {
                var path = AssetDatabase.GetAssetPath(l.animationClip);
                guid = AssetDatabase.AssetPathToGUID(path);
            }

            unchecked
            {
                int h = 17;
                h = h * 31 + guid.GetHashCode();
                h = h * 31 + (l.menuName?.GetHashCode() ?? 0);
                h = Math.Abs(h);
                return Min + (h % (Max - Min + 1));
            }
        }

        private static int NextFree(int start, HashSet<int> used)
        {
            for (int i = 0; i <= (Max - Min); i++)
            {
                int v = Min + ((start - Min + i) % (Max - Min + 1));
                if (!used.Contains(v)) return v;
            }

            throw new Exception("No free slot");
        }
    }

    internal static class NameUtil
    {
        private static readonly char[] Base32 = "abcdefghijklmnopqrstuvwxyz234567".ToCharArray();

        public static string MakeAutoParam(string prefix, int len)
        {
            var rnd = new System.Random(Guid.NewGuid().GetHashCode());
            var s = new string(Enumerable.Range(0, len)
                .Select(_ => Base32[rnd.Next(Base32.Length)]).ToArray());
            return $"{prefix}_{s}";
        }
    }

    internal static class SerializedPropertyExt
    {
        public static void SetString(this SerializedProperty p, string v)
        {
            if (p != null && p.propertyType == SerializedPropertyType.String) p.stringValue = v;
        }

        public static void SetBool(this SerializedProperty p, bool v)
        {
            if (p != null && p.propertyType == SerializedPropertyType.Boolean) p.boolValue = v;
        }

        public static void SetInt(this SerializedProperty p, int v)
        {
            if (p != null && p.propertyType == SerializedPropertyType.Integer) p.intValue = v;
        }
    }
}
#endif