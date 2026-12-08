using UnityEditor;
using UnityEditor.SceneManagement;

namespace GCEditor
{
    static class SceneEntry
    {
        public const string ScenePath="Assets/GCEditor/Player.unity";
        [MenuItem("GCEditor/打开编辑器场景")]
        public static void Open()
        {
            if(EditorApplication.isPlaying||!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            EditorSceneManager.OpenScene(ScenePath);
        }
    }
}
