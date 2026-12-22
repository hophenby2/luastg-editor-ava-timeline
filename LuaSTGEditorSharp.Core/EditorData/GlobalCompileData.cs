using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LuaSTGEditorSharp.EditorData.Compile;

namespace LuaSTGEditorSharp.EditorData
{
    public static class GlobalCompileData
    {
        public static TreeNode SCDebugger = null;
        // 只在同步编译控制器预览时使用，不改变完整导出或普通调试的节点范围。
        [ThreadStatic] public static Func<TreeNode, bool> SpellPreviewFilter;
        public static TreeNode StageDebugger = null;
    }
}
