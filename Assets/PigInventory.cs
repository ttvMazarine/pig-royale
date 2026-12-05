using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// All inventory gameplay tunables live here. Holy Shield never reads these values.
public static class PigInventorySettings
{
    public const int AppleStack = 3, ShieldStack = 1;
    public const float AppleHeal = 25f, ShieldGain = 25f, MaxShield = 100f;
    public const float AppleChannel = 1f, ShieldChannel = 1.5f;
    public const float BubbleDuration = 3f, BubbleReduction = 0.8f, ChannelMoveMultiplier = 0.6f;
    public const int ChestMinItems = 1, ChestMaxItems = 2;
    public const float ChestAppleChance = 0.7f, PickupRange = 1.8f;
    public const float DropLifetime = 180f, NetworkRetry = 0.3f;
    // Dropping items [G]: tap = one, hold = the whole slot
    public const float DropHoldTime = 0.4f;          // hold this long to drop the whole slot
    public const float DropSelfPickupDelay = 1.5f;   // your own dropped items ignore you this long
    public const float DropForwardDistance = 1.3f;   // dropped items land this far in front of the pig
    public const float DropSpread = 0.45f;           // several dropped items fan out this far
}

public enum PigInventoryItem { Apple, Shield }
public enum PigInventoryCommand { OpenChest, Pickup, UseApple, UseShield, Drop }

public partial class PigFighter
{
    public int goldenApples { get; private set; }
    public int shieldItems { get; private set; }
    public int selectedInventorySlot { get; private set; } = 1;
    public float shieldPoints;
    private float itemBubbleUntil;
    private GameObject itemBubbleVisual;
    private int channelSlot;
    private float channelElapsed;
    private bool awaitingItemUse;
    private float inventoryMessageUntil;
    private string inventoryMessage = "";
    private int shieldSendSequence, shieldReceiveSequence;
    private bool dropKeyWasDown, dropHoldFired;
    private float dropPressStart;
    private string cachedDropHint, cachedDropHintKey;
    public bool IsUsingItem => channelSlot != 0 || awaitingItemUse;
    public float ItemBubbleRemaining => Mathf.Max(0f, itemBubbleUntil - Time.time);
    public float ItemChannelProgress => awaitingItemUse ? 1f : channelSlot == 0 ? 0f :
        Mathf.Clamp01(channelElapsed / (channelSlot == 2 ? PigInventorySettings.AppleChannel : PigInventorySettings.ShieldChannel));

    private void TickInventory()
    {
        if (PigGame.Instance == null) return;
        PigInventoryWorld.Ensure();
        if (!isNetworkRemote && !isEliminated) PollInventorySelection();
        if (isEliminated || isDowned || isBattleBusPassenger || isSkydiving || stunTimer > 0f ||
            PigGame.Instance.matchEnded || ridingVehicle != null) CancelItemChannel();
        if (isEliminated || isDowned || PigGame.Instance.matchEnded) ClearItemShield();
        bool bubble = ItemBubbleRemaining > 0f;
        if (bubble && itemBubbleVisual == null)
            itemBubbleVisual = PigInventoryVisuals.CreateShield(transform, 3.45f, 1f);
        if (!bubble && itemBubbleVisual != null) { Destroy(itemBubbleVisual); itemBubbleVisual = null; }
    }

    public int NextInventoryShieldSequence() => ++shieldSendSequence;

    public void ApplyInventoryShield(int sequence, float points, float remaining)
    {
        if (!isNetworkRemote || sequence <= shieldReceiveSequence) return;
        shieldReceiveSequence = sequence;
        shieldPoints = isDowned || isEliminated ? 0f : Mathf.Clamp(points, 0f, PigInventorySettings.MaxShield);
        itemBubbleUntil = isDowned || isEliminated ? 0f : Time.time + Mathf.Clamp(remaining, 0f, PigInventorySettings.BubbleDuration);
    }

    public void SetInventory(int apples, int shields)
    {
        goldenApples = Mathf.Clamp(apples, 0, PigInventorySettings.AppleStack);
        shieldItems = Mathf.Clamp(shields, 0, PigInventorySettings.ShieldStack);
    }

    private void SelectInventorySlot(int slot)
    {
        if (slot == selectedInventorySlot) return;
        CancelItemChannel();
        selectedInventorySlot = slot;
    }

    private bool CanChannelItem => !isEliminated && !isDowned && !isBattleBusPassenger && !isSkydiving &&
        stunTimer <= 0f && slipTimer <= 0f && ultRootTimer <= 0f && derbyTimer <= 0f &&
        !isTackling && !isNitroRamming && !isSlamming && !isDivineAscending && !isSatelliteTargeting &&
        dodgeTimer <= 0f && riptideTimer <= 0f && ridingVehicle == null;

    private void StartItemChannel()
    {
        if (!CanChannelItem || IsUsingItem || PigInventoryWorld.Ensure().IsPending(this)) return;
        if (selectedInventorySlot == 2 && goldenApples > 0)
        {
            if (currentHP >= maxHP) { ShowInventoryMessage("FULL HP"); return; }
        }
        else if (selectedInventorySlot == 3 && shieldItems > 0)
        {
            if (shieldPoints >= PigInventorySettings.MaxShield) { ShowInventoryMessage("SHIELD FULL"); return; }
        }
        else return;
        CancelChestOpenHold();
        isSliding = false;
        channelSlot = selectedInventorySlot;
        channelElapsed = 0f;
    }

    private void ShowInventoryMessage(string message)
    {
        inventoryMessage = message;
        inventoryMessageUntil = Time.time + 1.2f;
    }

    public void CancelItemChannel()
    {
        // A completed use is already committed to the host; only the unfinished channel is cancelable.
        channelSlot = 0;
        channelElapsed = 0f;
    }

    private void ClearItemShield()
    {
        CancelItemChannel();
        shieldPoints = 0f;
        itemBubbleUntil = 0f;
        if (itemBubbleVisual != null) { Destroy(itemBubbleVisual); itemBubbleVisual = null; }
    }

    private void PollInventorySelection()
    {
        if (!isAI && !(PigGame.Instance != null && (PigGame.Instance.isPaused || PigGame.Instance.isSpectating)))
        {
            if (PigKeybinds.WasPressedThisFrame(PigBindAction.Slot1)) SelectInventorySlot(1);
            if (PigKeybinds.WasPressedThisFrame(PigBindAction.Slot2)) SelectInventorySlot(2);
            if (PigKeybinds.WasPressedThisFrame(PigBindAction.Slot3)) SelectInventorySlot(3);
            float scroll = 0f;
#if ENABLE_INPUT_SYSTEM
            if (Mouse.current != null) scroll = Mouse.current.scroll.ReadValue().y;
#else
            try { scroll = Input.mouseScrollDelta.y; } catch { }
#endif
            if (Mathf.Abs(scroll) > 0.01f) SelectInventorySlot((selectedInventorySlot - 1 + (scroll > 0f ? 2 : 1)) % 3 + 1);
            PollDropInput();
        }
        else dropKeyWasDown = false;
    }

    // [G] tap = drop one, hold = drop the whole selected slot. Goes through the host like every other inventory change.
    private void PollDropInput()
    {
        bool down = PigKeybinds.IsPressed(PigBindAction.DropItem);
        if (down && !dropKeyWasDown) { dropPressStart = Time.time; dropHoldFired = false; }
        if (down && !dropHoldFired && Time.time - dropPressStart >= PigInventorySettings.DropHoldTime)
        {
            dropHoldFired = true;
            RequestDrop(true);
        }
        if (!down && dropKeyWasDown && !dropHoldFired) RequestDrop(false);
        dropKeyWasDown = down;
    }

    private bool CanDropItem => !isEliminated && !isDowned && !isSkydiving && !isBattleBusPassenger && !IsUsingItem;

    private void RequestDrop(bool wholeSlot)
    {
        if (!CanDropItem) return;
        int have = selectedInventorySlot == 2 ? goldenApples : selectedInventorySlot == 3 ? shieldItems : 0;
        if (have <= 0) return;
        PigInventoryItem item = selectedInventorySlot == 2 ? PigInventoryItem.Apple : PigInventoryItem.Shield;
        PigInventoryWorld.Ensure().Request(this, PigInventoryCommand.Drop, wholeSlot ? have : 1, (int)item);
    }

    public void CompleteInventoryDrop(bool accepted)
    {
        if (accepted && ((selectedInventorySlot == 2 && goldenApples == 0) || (selectedInventorySlot == 3 && shieldItems == 0)))
            SelectInventorySlot(1);
    }

    private void HandleInventoryActions(ref bool tackle, ref bool primary, ref bool secondary, ref bool ultimate)
    {
        if (!CanChannelItem) CancelItemChannel();
        if (isAI && CanChannelItem)
        {
            // Only channel when nobody is shooting at it (PigBotRetreat.cs): taking damage cancels the channel anyway
            bool safe = AiSafeToHeal();
            if (!IsUsingItem && safe && goldenApples > 0 && currentHP <= maxHP - PigInventorySettings.AppleHeal)
            { SelectInventorySlot(2); StartItemChannel(); }
            else if (!IsUsingItem && safe && shieldItems > 0 && shieldPoints <= PigInventorySettings.MaxShield - PigInventorySettings.ShieldGain)
            { SelectInventorySlot(3); StartItemChannel(); }
            if (IsUsingItem) { tackle = primary = secondary = ultimate = false; }
        }
        if (primary || secondary || ultimate) CancelItemChannel();
        if (tackle)
        {
            if (IsUsingItem) { CancelItemChannel(); tackle = false; }
            else if (!isAI && selectedInventorySlot != 1)
            {
                if (!primary && !secondary && !ultimate) StartItemChannel();
                tackle = false;
            }
        }
    }

    private void AdvanceItemChannel()
    {
        if (channelSlot == 0 || (PigGame.Instance != null && PigGame.Instance.isPaused)) return;
        if (!CanChannelItem) { CancelItemChannel(); return; }
        channelElapsed += Time.deltaTime;
        float duration = channelSlot == 2 ? PigInventorySettings.AppleChannel : PigInventorySettings.ShieldChannel;
        if (channelElapsed < duration) return;
        PigInventoryCommand command = channelSlot == 2 ? PigInventoryCommand.UseApple : PigInventoryCommand.UseShield;
        CancelItemChannel();
        awaitingItemUse = true;
        if (!PigInventoryWorld.Ensure().Request(this, command, 0)) awaitingItemUse = false;
    }

    public void CompleteInventoryUse(PigInventoryCommand command, bool accepted)
    {
        awaitingItemUse = false;
        if (!accepted || isEliminated || isDowned) return;
        float hpBefore = currentHP, shieldBefore = shieldPoints;
        if (command == PigInventoryCommand.UseApple) Heal(PigInventorySettings.AppleHeal);
        else if (command == PigInventoryCommand.UseShield)
        {
            itemBubbleUntil = Time.time + PigInventorySettings.BubbleDuration;
            shieldPoints = Mathf.Min(PigInventorySettings.MaxShield, shieldPoints + PigInventorySettings.ShieldGain);
        }
        if (PigTraining.Active != null)
            PigTraining.Active.NotifyItemUsed(this, command, currentHP - hpBefore, shieldPoints - shieldBefore);
        if ((selectedInventorySlot == 2 && goldenApples == 0) || (selectedInventorySlot == 3 && shieldItems == 0))
            SelectInventorySlot(1);
        if (PigInventoryWorld.Ensure().Networked)
            PigMultiplayerController.Instance.SendInventoryShield(this, NextInventoryShieldSequence());
    }

    public void DrawInventoryHud(float hudTop)
    {
        float x = PigUI.Width * 0.5f - 162f;
        for (int i = 1; i <= 3; i++)
        {
            string key = PigKeybinds.GetBindDisplayString(i == 1 ? PigBindAction.Slot1 : i == 2 ? PigBindAction.Slot2 : PigBindAction.Slot3);
            string label = i == 1 ? "TACKLE" : i == 2 ? "APPLE " + goldenApples + "/" + PigInventorySettings.AppleStack : "SHIELD " + shieldItems + "/" + PigInventorySettings.ShieldStack;
            Color previous = GUI.color;
            GUI.color = selectedInventorySlot == i ? new Color(0.45f, 0.85f, 1f) : Color.white;
            GUI.Box(new Rect(x + (i - 1) * 110f, hudTop - 48f, 106f, 42f), key + "\n" + label);
            GUI.color = previous;
            int count = i == 2 ? goldenApples : i == 3 ? shieldItems : 0;
            if (i == selectedInventorySlot && count > 0)
            {
                string dropKey = PigKeybinds.GetBindDisplayString(PigBindAction.DropItem);
                if (cachedDropHintKey != dropKey) { cachedDropHintKey = dropKey; cachedDropHint = "[" + dropKey + "] DROP"; }
                GUI.Box(new Rect(x + (i - 1) * 110f + 13f, hudTop - 72f, 80f, 22f), cachedDropHint);
            }
        }
        if (IsUsingItem)
        {
            float y = PigUI.Height * 0.5f + 48f;
            GUI.Box(new Rect(PigUI.Width * 0.5f - 100f, y, 200f, 40f), channelSlot == 2 ? "EATING APPLE" : awaitingItemUse ? "USING ITEM..." : "ACTIVATING SHIELD");
            Color previous = GUI.color;
            GUI.color = new Color(0.3f, 0.75f, 1f);
            GUI.DrawTexture(new Rect(PigUI.Width * 0.5f - 94f, y + 28f, 188f * ItemChannelProgress, 7f), Texture2D.whiteTexture);
            GUI.color = previous;
        }
        if (Time.time < inventoryMessageUntil)
            GUI.Box(new Rect(PigUI.Width * 0.5f - 90f, PigUI.Height * 0.5f + 94f, 180f, 26f), inventoryMessage);
    }
}

public static class PigInventoryVisuals
{
    public static GameObject CreateShield(Transform parent, float diameter, float centerHeight)
    {
        GameObject root = new GameObject("InventoryShield");
        root.transform.SetParent(parent, false);
        GameObject model = PigGame.LoadAbilityModel("Force field.fbx");
        if (model == null)
        {
            // An open wire bubble keeps the pig visible even when the FBX is unavailable.
            model = new GameObject("ShieldFallback");
            Material material = PigGame.MakeMaterial(new Color(0.15f, 0.65f, 1f), null, 0.2f);
            for (int axis = 0; axis < 3; axis++)
            {
                GameObject circle = new GameObject("ShieldRing");
                circle.transform.SetParent(model.transform, false);
                LineRenderer line = circle.AddComponent<LineRenderer>();
                line.useWorldSpace = false; line.loop = true; line.positionCount = 40;
                line.widthMultiplier = 0.012f; line.sharedMaterial = material;
                for (int i = 0; i < 40; i++)
                {
                    float angle = i * Mathf.PI * 2f / 40f;
                    float a = Mathf.Cos(angle) * 0.5f, b = Mathf.Sin(angle) * 0.5f;
                    line.SetPosition(i, axis == 0 ? new Vector3(a, b, 0f) : axis == 1 ? new Vector3(a, 0f, b) : new Vector3(0f, a, b));
                }
            }
        }
        model.transform.SetParent(root.transform, false);
        model.transform.localPosition = Vector3.zero;
        Bounds bounds = PigGame.GetModelBounds(model);
        float maxDimension = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
        if (maxDimension > 0.001f) model.transform.localScale *= diameter / maxDimension;
        bounds = PigGame.GetModelBounds(model);
        Vector3 center = root.transform.InverseTransformPoint(bounds.center);
        model.transform.localPosition += new Vector3(0f, centerHeight, 0f) - center;
        foreach (Collider collider in model.GetComponentsInChildren<Collider>(true))
        { collider.enabled = false; UnityEngine.Object.Destroy(collider); }
        return root;
    }
}
