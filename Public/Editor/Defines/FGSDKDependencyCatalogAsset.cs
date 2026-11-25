using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FunGlobalSDK.Public.Define.Editor
{
    [CreateAssetMenu(fileName = "FGSDKDependencyCatalog", menuName = "FGSDK/Dependency Catalog")]
    public class FGSDKDependencyCatalogAsset : ScriptableObject
    {
        [SerializeField]
        private List<FGSDKDependencyDefinition> _modules = new List<FGSDKDependencyDefinition>();

        [SerializeField]
        private List<FGSDKDependencyDefinition> _thirdParties = new List<FGSDKDependencyDefinition>();

        public IReadOnlyList<FGSDKDependencyDefinition> Modules      => _modules;
        public IReadOnlyList<FGSDKDependencyDefinition> ThirdParties => _thirdParties;

        public IEnumerable<FGSDKDependencyDefinition> All =>
            _modules.Concat(_thirdParties);

        public bool TryGet(string id, out FGSDKDependencyDefinition definition)
        {
            definition = All.FirstOrDefault(x =>
                string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
            return definition != null;
        }

        public IEnumerable<string> GetWatchedPaths()
        {
            foreach (var def in All)
            {
                if (!string.IsNullOrWhiteSpace(def.RemoveFolder))
                    yield return def.RemoveFolder;

                foreach (var file in def.FilePaths)
                {
                    if (!string.IsNullOrWhiteSpace(file))
                        yield return file;
                }
            }

            yield return "Packages/manifest.json";
            yield return "Packages/packages-lock.json";
        }

        /// <summary>Populates both lists by splitting entries on their Kind.</summary>
        internal void SetEntries(IEnumerable<FGSDKDependencyDefinition> entries)
        {
            _modules      = new List<FGSDKDependencyDefinition>();
            _thirdParties = new List<FGSDKDependencyDefinition>();

            foreach (var entry in entries)
            {
                if (entry.Kind == FGSDKDependencyKind.Module)
                    _modules.Add(entry);
                else
                    _thirdParties.Add(entry);
            }
        }
    }
}
