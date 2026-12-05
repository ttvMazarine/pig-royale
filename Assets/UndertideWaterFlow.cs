using UnityEngine;

// Shared flowing caustics on Undertide's water curtains and canals.
public sealed class UndertideWaterFlow : MonoBehaviour
{
    public Material water;
    private void Update()
    {
        if(water==null)return;
        Vector2 offset=new Vector2(Mathf.Sin(Time.time*.15f)*.025f,-Time.time*.22f);
        water.mainTextureOffset=offset;
        if(water.HasProperty("_BaseMap"))water.SetTextureOffset("_BaseMap",offset);
    }
}
