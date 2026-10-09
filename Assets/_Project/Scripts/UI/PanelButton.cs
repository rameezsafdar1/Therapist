using UnityEngine;
using UnityEngine.UI;

namespace TherapistVR
{
    /// <summary>A control panel button that submits one session command when pressed.</summary>
    [RequireComponent(typeof(Button))]
    public class PanelButton : MonoBehaviour
    {
        [SerializeField] CommandType command;
        [SerializeField] float meters;
        [SerializeField] float seconds;

        void Awake()
        {
            GetComponent<Button>().onClick.AddListener(() =>
                SessionController.Instance?.Submit(command, meters, seconds));
        }
    }
}
