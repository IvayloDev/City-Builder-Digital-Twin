using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;
using CityTwin.Calibration;

/// <summary>
/// KlakSpout keeps its SpoutResources asset (the blit shader) in the package. Senders made at runtime need it, so each
/// scene that is built or entered in Play mode gets it handed to its ProjectionOutputRig here. Nothing to wire by hand.
/// </summary>
internal sealed class SpoutResourcesInjector : IProcessSceneWithReport
{
    private const string PackagePath = "Packages/jp.keijiro.klak.spout/Editor/SpoutResources.asset";

    public int callbackOrder => 0;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        var resources = Find();
        if (resources == null)
        {
            Debug.LogWarning("[SpoutResourcesInjector] KlakSpout's SpoutResources asset not found; the game won't send Spout.");
            return;
        }
        foreach (var root in scene.GetRootGameObjects())
            foreach (var rig in root.GetComponentsInChildren<ProjectionOutputRig>(true))
                rig.SetSpoutResources(resources);
    }

    private static Klak.Spout.SpoutResources Find()
    {
        var resources = AssetDatabase.LoadAssetAtPath<Klak.Spout.SpoutResources>(PackagePath);
        if (resources != null) return resources;
        foreach (var guid in AssetDatabase.FindAssets("t:SpoutResources"))
        {
            resources = AssetDatabase.LoadAssetAtPath<Klak.Spout.SpoutResources>(AssetDatabase.GUIDToAssetPath(guid));
            if (resources != null) return resources;
        }
        return null;
    }
}
