using UnityEngine;

public class VRCameraFollower : MonoBehaviour
{
    [Tooltip("Target anchor inside the vehicle cabin")]
    public Transform targetAnchor;

    [Tooltip("Movement interpolation speed")]
    public float positionSmoothness = 25f;

    [Tooltip("Rotation interpolation speed")]
    public float rotationSmoothness = 20f;

    private void LateUpdate()
    {
        if (targetAnchor == null) return;

        // Smoothly match the camera position with the anchor
        transform.position = Vector3.Lerp(transform.position, targetAnchor.position, Time.deltaTime * positionSmoothness);
        
        // Smoothly match the camera rotation using spherical linear interpolation
        transform.rotation = Quaternion.Slerp(transform.rotation, targetAnchor.rotation, Time.deltaTime * rotationSmoothness);
    }
}