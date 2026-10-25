using UnityEngine;
using UnityEngine.InputSystem;

public class animationController : MonoBehaviour
{

    public InputActionProperty grabAction;
    public InputActionProperty triggerAction;

    public Animator myAnimator;
    

    // Update is called once per frame
    void Update()
    {
        float grabValue = grabAction.action.ReadValue<float>();
        float triggerValue = triggerAction.action.ReadValue<float>();

        myAnimator.SetFloat("grab", grabValue);
        myAnimator.SetFloat("trigger", triggerValue);


        
    }
}
