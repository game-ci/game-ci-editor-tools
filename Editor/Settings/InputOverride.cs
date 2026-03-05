using UnityEngine;

namespace GameCI.EditorTools.Settings
{
    [System.Serializable]
    public class InputOverride
    {
        [SerializeField]
        public string Key;
        [SerializeField]
        public bool Active;
    }
}
