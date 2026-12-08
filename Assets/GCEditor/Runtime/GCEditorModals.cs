using UnityEngine;
namespace GCEditor
{
    [DefaultExecutionOrder(-101)]
    public sealed class GCEditorModals : MonoBehaviour
    {
        internal static readonly bool TraceInput=System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-gc-input-trace")>=0;
        [System.NonSerialized] public GCEditorScene Owner;
        void OnGUI(){if(Owner&&Owner.enabled)Owner.DrawModalSurface();}
    }
}
