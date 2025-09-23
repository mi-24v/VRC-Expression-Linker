#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace miwpayou0808.VrcExpressionLinker.Editor
{
    using RuntimeSetting = miwpayou0808.VrcExpressionLinker.VrcExpressionLinkerSetting;
    using RuntimeLink    = miwpayou0808.VrcExpressionLinker.ExpressionMenuLink;

    [CustomEditor(typeof(RuntimeSetting))]
    public class VrcExpressionLinkerSettingEditor : UnityEditor.Editor
    {
        private bool _showPreview;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var setting = (RuntimeSetting)target;

            EditorGUILayout.Space(8);
            if (GUILayout.Button("1) 値を自動採番（ハッシュ）して保存"))
            {
                Undo.RecordObject(setting, "Auto-assign Values");
                IntValueAllocator.EnsureValues(setting);
                EditorUtility.DisplayDialog("VRC Expression Linker", "未割当（0）の要素にハッシュ由来の値を採番しました。", "OK");
            }

            _showPreview = EditorGUILayout.Foldout(_showPreview, "割当済み値（読み取り専用プレビュー）");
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

            EditorGUILayout.Space(8);
            using (new EditorGUI.DisabledScope(setting.expressionMenuLinks == null || setting.expressionMenuLinks.Count == 0))
            {
                if (GUILayout.Button("2) Animatorレイヤーを生成（int param == 値 で遷移）"))
                {
                    TryGenerateAnimator(setting);
                }
            }

            EditorGUILayout.Space(8);
            using (new EditorGUI.DisabledScope(setting.expressionMenuLinks == null || setting.expressionMenuLinks.Count == 0))
            {
                if (GUILayout.Button("3)（任意）MAメニュー雛形を作成（同一intをセットする項目群）"))
                {
                    TryScaffoldMenu(setting);
                }
            }

            EditorGUILayout.HelpBox(
                "手順:\n" +
                "1) 値を自動採番（ハッシュ）… expressionMenuLinks の Value を埋めて保存（既存は保持）\n" +
                "2) Animator レイヤー生成 … int パラメータで各値へ遷移するステート群を自動作成\n" +
                "3) メニュー雛形 … Modular Avatar 側に SubMenu/子項目（値セット）を雛形生成（任意）",
                MessageType.Info);
        }

        // ---------------- Animator 生成 ----------------

        private void TryGenerateAnimator(RuntimeSetting setting)
        {
            // 0) 値の割当（未割当のみ）
            IntValueAllocator.EnsureValues(setting);

            // 1) アバタールート推定（選択中）
            var go = Selection.activeGameObject;
            if (go == null) { Fail("アバターのRoot GameObjectを選択して実行してください。"); return; }

            var avatarDesc = GetComponentByTypeName(go, "VRCAvatarDescriptor");
            if (avatarDesc == null) { Fail("選択対象に VRCAvatarDescriptor が見つかりません。"); return; }

            // 2) paramName 決定
            bool autoCreated = false;
            var paramName = setting.expressionParameterName;
            if (string.IsNullOrWhiteSpace(paramName))
            {
                paramName = NameUtil.MakeAutoParam("vrcmaexpr", 8);
                autoCreated = true;
                setting.expressionParameterName = paramName;
                EditorUtility.SetDirty(setting);
            }

            // 3) MA / VRC のパラメータ存在チェック（Int）
            bool existsInMA  = ExistsInModularAvatarParameters_Int(go, paramName);
            bool existsInVRC = ExistsInVRCExpressionParameters_Int(avatarDesc, paramName);

            if (!existsInMA && !existsInVRC)
            {
                if (autoCreated)
                {
                    EnsureInMAParameters_Int(go, paramName, isSaved: true);
                    existsInMA = true;
                }
                else
                {
                    Fail($"指定パラメータ '{paramName}' は MA Parameters / VRC Expression Parameters のいずれにも存在しません（型: Int）。");
                    return;
                }
            }

            // 4) Animator セットアップ（Intパラメータ == link.Value で各状態へ）
            SetupAnimatorLayer_Int(go, setting, paramName);

            EditorUtility.DisplayDialog("VRC Expression Linker",
                $"OK: Animatorレイヤー '{setting.animatorLayerName}' に param '{paramName}'（int）で状態遷移を構築しました。",
                "OK");
        }

        private static void SetupAnimatorLayer_Int(GameObject root, RuntimeSetting setting, string paramName)
        {
            var animator = root.GetComponent<Animator>();
            if (animator == null || animator.runtimeAnimatorController == null)
            {
                Fail("Animator / Controller が見つかりません（FX想定）。");
                return;
            }

            var ctrl = animator.runtimeAnimatorController as AnimatorController;
            if (ctrl == null) { Fail("AnimatorController ではありません。"); return; }

            // int パラメータ追加
            if (!ctrl.parameters.Any(p => p.name == paramName))
                ctrl.AddParameter(paramName, AnimatorControllerParameterType.Int);

            // レイヤー
            var layer = ctrl.layers.FirstOrDefault(l => l.name == setting.animatorLayerName);
            if (layer.stateMachine == null && setting.createAnimatorLayerIfMissing)
            {
                layer = new AnimatorControllerLayer
                {
                    name = setting.animatorLayerName,
                    defaultWeight = 1f,
                    stateMachine = new AnimatorStateMachine()
                };
                ctrl.AddLayer(layer);
            }
            if (layer.stateMachine == null)
            {
                Fail("対象レイヤーが見つからず、作成も無効になっています。");
                return;
            }

            var sm = layer.stateMachine;

            // 既存の自動生成ステート（命名規則）を掃除（任意）
            foreach (var st in sm.states.Where(s => s.state.name.StartsWith("Val_")).ToArray())
            {
                sm.RemoveState(st.state);
            }

            // Off(default)
            var off = sm.states.FirstOrDefault(s => s.state.name == "Off").state;
            if (off == null)
            {
                off = sm.AddState("Off");
                off.motion = null;
            }
            sm.defaultState = off;

            // 値ごとのステート生成
            foreach (var link in setting.expressionMenuLinks)
            {
                if (link == null || link.animationClip == null) continue;

                var stateName = $"Val_{link.Value}_{San(link.menuName)}";
                var on = sm.AddState(stateName);
                on.motion = link.animationClip;

                // Off -> On (param == value)
                var toOn = off.AddTransition(on);
                toOn.hasExitTime = false;
                toOn.hasFixedDuration = true;
                toOn.duration = 0f;
                toOn.AddCondition(AnimatorConditionMode.Equals, link.Value, paramName);

                // On -> Off (param != value)
                var toOff = on.AddTransition(off);
                toOff.hasExitTime = false;
                toOff.hasFixedDuration = true;
                toOff.duration = 0f;
                toOff.AddCondition(AnimatorConditionMode.NotEqual, link.Value, paramName);
            }

            // defaultValue に戻す経路（任意でOffへ合流）
            // ここでは Off に Equals(defaultValue) の遷移を張らず、
            // On 側の NotEqual 条件で自動的に外れる構成にしている。
        }

        private static string San(string s)
        {
            if (string.IsNullOrEmpty(s)) return "Unnamed";
            var arr = s.Where(char.IsLetterOrDigit).ToArray();
            return arr.Length == 0 ? "Unnamed" : new string(arr);
        }

        // ---------------- MA メニュー雛形（任意） ----------------
        // ここでは「SubMenu直下に Button（押下で int 値をセット）」の雛形だけ用意。
        // 実際の MA/SDK バージョン差を吸収するため、SerializedObject で緩やかにアクセスします。
        private void TryScaffoldMenu(RuntimeSetting setting)
        {
            var go = Selection.activeGameObject;
            if (go == null) { Fail("アバターのRoot GameObjectを選択してください。"); return; }

            // paramName 確定（空なら自動生成＋MA Int追加）
            IntValueAllocator.EnsureValues(setting);
            if (string.IsNullOrWhiteSpace(setting.expressionParameterName))
            {
                setting.expressionParameterName = NameUtil.MakeAutoParam("vrcmaexpr", 8);
                EnsureInMAParameters_Int(go, setting.expressionParameterName, isSaved: true);
                EditorUtility.SetDirty(setting);
            }

            // SubMenuコンテナとして ModularAvatarMenuItem を1つ
            EnsureMenuItemSubMenu(go, $"Expressions/{setting.expressionParameterName}");

            // 各リンク用の子Buttonを生成（param に特定の int をセットする想定）
            foreach (var link in setting.expressionMenuLinks)
            {
                if (link?.animationClip == null) continue;
                EnsureMenuItemButton_SetInt(go, setting.expressionParameterName, link.Value,
                    menuPath: $"Expressions/{setting.expressionParameterName}/{link.menuName}");
            }

            EditorUtility.DisplayDialog("VRC Expression Linker",
                "MAメニューの雛形を作成しました（SubMenu配下にButton群）。必要に応じて微調整してください。", "OK");
        }

        // --------------- MA/VRC Parameters 存在確認・追加 ---------------

        private static bool ExistsInVRCExpressionParameters_Int(Component avatarDesc, string param)
        {
            try
            {
                var so = new SerializedObject(avatarDesc);
                var prop = so.FindProperty("expressionParameters");
                if (prop == null) return false;
                var objRef = prop.objectReferenceValue as ScriptableObject;
                if (objRef == null) return false;

                var soParams = new SerializedObject(objRef);
                var arr = soParams.FindProperty("parameters"); // VRCExpressionParameters.parameters
                if (arr == null || !arr.isArray) return false;

                for (int i = 0; i < arr.arraySize; i++)
                {
                    var elem = arr.GetArrayElementAtIndex(i);
                    var nameProp = elem.FindPropertyRelative("name");
                    if (nameProp != null && nameProp.stringValue == param)
                    {
                        var typeProp = elem.FindPropertyRelative("valueType");
                        // enum の表示名に依存するので "Int" 表示を確認
                        if (typeProp != null && typeProp.propertyType == SerializedPropertyType.Enum)
                        {
                            var ok = EnumDisplayEquals(typeProp, "Int");
                            return ok;
                        }
                        return true;
                    }
                }
                return false;
            }
            catch { return false; }
        }

        private static bool ExistsInModularAvatarParameters_Int(GameObject root, string param)
        {
            var t = GetTypeByName("ModularAvatarParameters");
            if (t == null) return false;

            var comp = root.GetComponent(t) ?? root.GetComponentInChildren(t, true);
            if (comp == null) return false;

            var so = new SerializedObject(comp);
            var list = so.FindProperty("parameters"); // MA側のリスト
            if (list == null || !list.isArray) return false;

            for (int i = 0; i < list.arraySize; i++)
            {
                var e = list.GetArrayElementAtIndex(i);
                var name = e.FindPropertyRelative("name");
                if (name != null && name.stringValue == param)
                {
                    var typeProp = e.FindPropertyRelative("valueType") ?? e.FindPropertyRelative("parameterType");
                    if (typeProp != null && typeProp.propertyType == SerializedPropertyType.Enum)
                        return EnumDisplayEquals(typeProp, "Int");
                    return true;
                }
            }
            return false;
        }

        private static void EnsureInMAParameters_Int(GameObject root, string param, bool isSaved)
        {
            var t = GetTypeByName("ModularAvatarParameters");
            if (t == null) { Fail("ModularAvatarParameters 型が見つかりません（MA未導入？）。"); return; }

            var comp = root.GetComponent(t) ?? root.AddComponent(t);

            var so = new SerializedObject(comp);
            var list = so.FindProperty("parameters");
            if (list == null || !list.isArray)
            {
                Fail("ModularAvatarParameters.parameters が見つかりません。MAのバージョンに非対応の可能性。");
                return;
            }

            // 既存チェック
            for (int i = 0; i < list.arraySize; i++)
            {
                var e = list.GetArrayElementAtIndex(i);
                var name = e.FindPropertyRelative("name");
                if (name != null && name.stringValue == param) return; // 既にある
            }

            list.InsertArrayElementAtIndex(list.arraySize);
            var ne = list.GetArrayElementAtIndex(list.arraySize - 1);

            ne.FindPropertyRelative("name")?.SetString(param);
            ne.FindPropertyRelative("isSaved")?.SetBool(isSaved);

            var typeProp = ne.FindPropertyRelative("valueType") ?? ne.FindPropertyRelative("parameterType");
            if (typeProp != null && typeProp.propertyType == SerializedPropertyType.Enum)
            {
                SetEnumByDisplay(typeProp, "Int");
            }

            so.ApplyModifiedProperties();
        }

        // ---------------- MA Menu 雛形ヘルパ ----------------

        private static void EnsureMenuItemSubMenu(GameObject root, string menuPath)
        {
            var t = GetTypeByName("ModularAvatarMenuItem");
            if (t == null) { Fail("ModularAvatarMenuItem 型が見つかりません（MA未導入？）。"); return; }

            var comp = root.GetComponent(t) ?? root.AddComponent(t);
            var so = new SerializedObject(comp);

            var ctl = so.FindProperty("control");
            if (ctl == null) { Fail("ModularAvatarMenuItem.control が見つかりません。"); return; }

            var typeProp = ctl.FindPropertyRelative("type");
            if (typeProp != null && typeProp.propertyType == SerializedPropertyType.Enum)
            {
                SetEnumByDisplay(typeProp, "SubMenu");
            }

            ctl.FindPropertyRelative("name")?.SetString(menuPath);

            so.ApplyModifiedProperties();
        }

        private static void EnsureMenuItemButton_SetInt(GameObject root, string paramName, int value, string menuPath)
        {
            var t = GetTypeByName("ModularAvatarMenuItem");
            if (t == null) return;

            // 新しい MenuItem を子として追加（簡易に root に積む）
            var comp = root.AddComponent(t);
            var so = new SerializedObject(comp);

            var ctl = so.FindProperty("control");
            if (ctl == null) return;

            var typeProp = ctl.FindPropertyRelative("type");
            if (typeProp != null && typeProp.propertyType == SerializedPropertyType.Enum)
                SetEnumByDisplay(typeProp, "Button"); // 押下で値セット

            ctl.FindPropertyRelative("name")?.SetString(menuPath);

            // parameter.name と parameter.value（名前は実装差があるため代表名で探索）
            var param = ctl.FindPropertyRelative("parameter");
            if (param != null)
            {
                param.FindPropertyRelative("name")?.SetString(paramName);
                // 値用のプロパティは MA の実装に依存（"value"/"floatValue"/"intValue" など）
                (param.FindPropertyRelative("intValue") ??
                 param.FindPropertyRelative("value"))?.SetInt(value);
            }

            so.ApplyModifiedProperties();
        }

        // ---------------- 低レベルユーティリティ ----------------

        private static Component GetComponentByTypeName(GameObject go, string typeName)
        {
            var t = GetTypeByName(typeName);
            return t == null ? null : go.GetComponent(t);
        }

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

        private static bool EnumDisplayEquals(SerializedProperty enumProp, string display)
        {
            var names = enumProp.enumDisplayNames;
            for (int i = 0; i < names.Length; i++)
                if (string.Equals(names[i], display, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static void SetEnumByDisplay(SerializedProperty enumProp, string display)
        {
            var names = enumProp.enumDisplayNames;
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], display, StringComparison.OrdinalIgnoreCase))
                {
                    enumProp.enumValueIndex = i;
                    return;
                }
            }
        }

        private static void Fail(string msg)
        {
            EditorUtility.DisplayDialog("VRC Expression Linker", msg, "OK");
            Debug.LogError($"[VrcExpressionLinker] {msg}");
        }
    }

    // --------------- ハッシュベースの値採番 ---------------

    internal static class IntValueAllocator
    {
        // 1..9999 範囲で割当。0 は未割当／default 用にリザーブ扱い
        private const int Min = 1;
        private const int Max = 9999;

        public static void EnsureValues(RuntimeSetting setting)
        {
            if (setting == null || setting.expressionMenuLinks == null) return;

            var used = new HashSet<int> { setting.defaultValue };
            foreach (var l in setting.expressionMenuLinks)
            {
                if (l != null && l.Value != 0) used.Add(l.Value);
            }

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
            throw new Exception("No free slot for int values.");
        }
    }

    // --------------- 名前生成 ---------------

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

    // --------------- SerializedProperty 簡易Setter ---------------

    internal static class SerializedPropertyExt
    {
        public static void SetString(this SerializedProperty p, string v)
        { if (p != null && p.propertyType == SerializedPropertyType.String) p.stringValue = v; }

        public static void SetBool(this SerializedProperty p, bool v)
        { if (p != null && p.propertyType == SerializedPropertyType.Boolean) p.boolValue = v; }

        public static void SetInt(this SerializedProperty p, int v)
        { if (p != null && p.propertyType == SerializedPropertyType.Integer) p.intValue = v; }
    }
}
#endif
