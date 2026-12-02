#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using UnityEngine.SceneManagement;
using System.Collections.Generic;

// Outil d'éditeur (ne fait pas partie du jeu) : trouve les objets qui ont un composant
// "Missing (Mono Script)", dans les scènes ouvertes et dans les prefabs du projet.
// Menu : Tools > Sightrack > Trouver les scripts manquants
public static class MissingScriptFinder
{
    [MenuItem("Tools/Sightrack/Trouver les scripts manquants")]
    private static void FindMissingScripts()
    {
        List<Object> found = new List<Object>();
        int total = 0;

        // 1) Scènes ouvertes
        for (int s = 0; s < SceneManager.sceneCount; s++)
        {
            Scene scene = SceneManager.GetSceneAt(s);
            if (!scene.isLoaded) continue;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                    if (count > 0)
                    {
                        total += count;
                        found.Add(t.gameObject);
                        Debug.LogWarning("[Scène " + scene.name + "] " + GetPath(t) + " : " + count + " script(s) manquant(s)", t.gameObject);
                    }
                }
            }
        }

        // 2) Prefabs du projet
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) continue;

            foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
            {
                int count = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (count > 0)
                {
                    total += count;
                    if (!found.Contains(prefab)) found.Add(prefab);
                    Debug.LogWarning("[Prefab " + path + "] " + GetPath(t) + " : " + count + " script(s) manquant(s)", prefab);
                }
            }
        }

        if (total == 0)
        {
            Debug.Log("Aucun script manquant trouvé dans les scènes ouvertes ni dans les prefabs.");
        }
        else
        {
            Selection.objects = found.ToArray(); // sélectionne les objets concernés
            Debug.Log(total + " script(s) manquant(s) trouvé(s). Clique sur chaque ligne jaune pour aller à l'objet.");
        }
    }

    private static string GetPath(Transform t)
    {
        string path = t.name;
        while (t.parent != null)
        {
            t = t.parent;
            path = t.name + "/" + path;
        }
        return path;
    }
}
#endif
