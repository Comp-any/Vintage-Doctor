using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;

namespace Vintagestory.GameContent;

[DocumentAsJson]
public abstract class EntityBehaviorContainer : EntityBehavior
{
	protected ICoreAPI Api;

	private InWorldContainer container;

	public bool hideClothing;

	private bool eventRegistered;

	[DocumentAsJson("Optional", "False", false)]
	private bool dropContentsOnDeath;

	public abstract InventoryBase Inventory { get; }

	public abstract string InventoryClassName { get; }

	protected EntityBehaviorContainer(Entity entity)
		: base(entity)
	{
		container = new InWorldContainer(() => Inventory, InventoryClassName);
	}

	public override bool TryEarlyLoadCollectibleMappings(IWorldAccessor worldForCollectibleResolve, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, bool resolveImports, EntityProperties entityProperties, JsonObject behaviorConfig)
	{
		OnLoadCollectibleMappings(worldForCollectibleResolve, oldBlockIdMapping, oldItemIdMapping, resolveImports);
		return true;
	}

	public override bool ShouldEarlyLoadCollectibleMappings()
	{
		return true;
	}

	public override void Initialize(EntityProperties properties, JsonObject attributes)
	{
		Api = entity.World.Api;
		container.Init(Api, () => entity.Pos.AsBlockPos, () =>
		{
			entity.WatchedAttributes.MarkPathDirty(InventoryClassName);
		});
		if (Api.Side == EnumAppSide.Client)
		{
			entity.WatchedAttributes.RegisterModifiedListener(InventoryClassName, inventoryModified);
		}
		dropContentsOnDeath = attributes?.IsTrue("dropContentsOnDeath") ?? false;
	}

	private void inventoryModified()
	{
		loadInv();
		entity.MarkShapeModified();
	}

	public override void OnGameTick(float deltaTime)
	{
		if (!eventRegistered && Inventory != null)
		{
			eventRegistered = true;
			Inventory.SlotModified += Inventory_SlotModified;
		}
	}

	public override void OnEntityDespawn(EntityDespawnData despawn)
	{
		if (Inventory != null)
		{
			Inventory.SlotModified -= Inventory_SlotModified;
		}
	}

	protected void Inventory_SlotModifiedBackpack(int slotid)
	{
		if (entity is EntityPlayer entityPlayer && entityPlayer.Player.InventoryManager.GetOwnInventory("backpack")[slotid] is ItemSlotBackpack)
		{
			entity.MarkShapeModified();
		}
	}

	protected virtual void Inventory_SlotModified(int slotid)
	{
		entity.MarkShapeModified();
	}

	public override void OnTesselation(ref Shape entityShape, string shapePathForLogging, ref bool shapeIsCloned, ref string[] willDeleteElements)
	{
		try
		{
			addGearToShape(ref entityShape, shapePathForLogging, ref shapeIsCloned, ref willDeleteElements);
		}
		catch (Exception innerException)
		{
			throw new Exception(string.Concat("Error tesselating entity ", entity.Code, " at ", entity.Pos.AsBlockPos?.ToString()), innerException);
		}
		base.OnTesselation(ref entityShape, shapePathForLogging, ref shapeIsCloned, ref willDeleteElements);
		if (Inventory != null)
		{
			ItemSlot itemSlot = Inventory.MaxBy((ItemSlot slot) => (!slot.Empty) ? slot.Itemstack.Collectible.LightHsv[2] : 0);
			if (!itemSlot.Empty)
			{
				entity.LightHsv = itemSlot.Itemstack.Collectible.GetLightHsv(entity.World.BlockAccessor, null, itemSlot.Itemstack);
			}
			else
			{
				entity.LightHsv = null;
			}
		}
	}

	protected virtual bool ShouldAddGearToShape(ItemSlot slot)
	{
		return true;
	}

	protected Shape addGearToShape(ref Shape entityShape, string shapePathForLogging, ref bool shapeIsCloned, ref string[] willDeleteElements)
	{
		IInventory inventory = Inventory;
		if (inventory == null || (!(entity is EntityPlayer) && inventory.Empty))
		{
			return entityShape;
		}
		foreach (ItemSlot item in inventory)
		{
			if (!item.Empty && !hideClothing && ShouldAddGearToShape(item))
			{
				entityShape = addGearToShape(entityShape, item, "default", shapePathForLogging, ref shapeIsCloned, ref willDeleteElements);
			}
		}
		if (shapeIsCloned && Api is ICoreClientAPI coreClientAPI)
		{
			EntityProperties entityType = Api.World.GetEntityType(entity.Code);
			if (entityType != null)
			{
				foreach (KeyValuePair<string, CompositeTexture> texture in entityType.Client.Textures)
				{
					CompositeTexture value = texture.Value;
					value.Bake(Api.Assets);
					coreClientAPI.EntityTextureAtlas.GetOrInsertTexture(value.Baked.TextureFilenames[0], out var textureSubId, out var _);
					value.Baked.TextureSubId = textureSubId;
					entity.Properties.Client.Textures[texture.Key] = texture.Value;
				}
			}
		}
		return entityShape;
	}

	protected virtual Shape addGearToShape(Shape entityShape, ItemSlot gearslot, string slotCode, string shapePathForLogging, ref bool shapeIsCloned, ref string[] willDeleteElements, Dictionary<string, StepParentElementTo> overrideStepParent = null)
	{
		if (gearslot.Empty || entityShape == null)
		{
			return entityShape;
		}
		IAttachableToEntity attachableToEntity = IAttachableToEntity.FromCollectible(gearslot.Itemstack.Collectible);
		if (attachableToEntity == null || !attachableToEntity.IsAttachable(entity, gearslot.Itemstack))
		{
			return entityShape;
		}
		if (!shapeIsCloned)
		{
			entityShape = entityShape.Clone();
			shapeIsCloned = true;
		}
		return addGearToShape(entityShape, gearslot.Itemstack, attachableToEntity, slotCode, shapePathForLogging, ref willDeleteElements, overrideStepParent);
	}

	public virtual Shape addGearToShape(Shape entityShape, ItemStack stack, IAttachableToEntity iatta, string slotCode, string shapePathForLogging, ref string[] willDeleteElements, Dictionary<string, StepParentElementTo> overrideStepParent = null)
	{
		IDictionary<string, CompositeTexture> collectedTextures = entity?.Properties.Client.Textures;
		return addGearToShape(Api, entity, (Api as ICoreClientAPI)?.EntityTextureAtlas, entityShape, stack, iatta, slotCode, shapePathForLogging, ref willDeleteElements, collectedTextures, overrideStepParent);
	}

	public static Shape addGearToShape(ICoreAPI api, Entity optionalTargetEntity, ITextureAtlasAPI targetAtlas, Shape entityShape, ItemStack stack, IAttachableToEntity iatta, string slotCode, string shapePathForLogging, ref string[] willDeleteElements, IDictionary<string, CompositeTexture> collectedTextures, Dictionary<string, StepParentElementTo> overrideStepParent = null)
	{
		if (stack == null || iatta == null)
		{
			return entityShape;
		}
		float damageEffect = 0f;
		JsonObject itemAttributes = stack.ItemAttributes;
		if (itemAttributes != null && itemAttributes["visibleDamageEffect"].AsBool())
		{
			damageEffect = Math.Max(0f, 1f - (float)stack.Collectible.GetRemainingDurability(stack) / (float)stack.Collectible.GetMaxDurability(stack) * 1.1f);
		}
		string[] disableElements = iatta.GetDisableElements(stack);
		if (disableElements != null)
		{
			willDeleteElements = willDeleteElements.Append(disableElements);
			entityShape.RemoveElements(disableElements);
		}
		string[] keepElements = iatta.GetKeepElements(stack);
		if (keepElements != null && willDeleteElements != null)
		{
			string[] array = keepElements;
			foreach (string value in array)
			{
				willDeleteElements = willDeleteElements.Remove(value);
			}
		}
		string texturePrefixCode = iatta.GetTexturePrefixCode(stack);
		if (optionalTargetEntity != null && optionalTargetEntity.Properties.Attributes?["useSlotPrefix"].AsBool() == true)
		{
			texturePrefixCode = ((texturePrefixCode != null) ? (texturePrefixCode + "-" + slotCode) : slotCode);
		}
		Shape shape = null;
		AssetLocation assetLocation = null;
		CompositeShape compositeShape = null;
		if (stack.Collectible is IWearableShapeSupplier wearableShapeSupplier)
		{
			shape = wearableShapeSupplier.GetShape(stack, optionalTargetEntity, texturePrefixCode);
		}
		if (shape == null)
		{
			compositeShape = iatta.GetAttachedShape(stack, slotCode);
			if (compositeShape == null)
			{
				return entityShape;
			}
			assetLocation = compositeShape.Base.CopyWithPathPrefixAndAppendixOnce("shapes/", ".json");
			shape = Shape.TryGet(api, assetLocation);
			if (shape == null)
			{
				api.World.Logger.Warning("Entity attachable shape {0} defined in {1} {2} not found or errored, was supposed to be at {3}. Shape will be invisible.", compositeShape.Base, stack.Class, stack.Collectible.Code, assetLocation);
				return entityShape;
			}
			shape.SubclassForStepParenting(texturePrefixCode, damageEffect);
			shape.ResolveReferences(api.World.Logger, assetLocation);
		}
		ICoreClientAPI capi = api as ICoreClientAPI;
		Dictionary<string, CompositeTexture> dictionary = null;
		if (capi != null)
		{
			dictionary = new Dictionary<string, CompositeTexture>();
			iatta.CollectTextures(stack, shape, texturePrefixCode, dictionary);
		}
		applyStepParentOverrides(overrideStepParent, shape);
		entityShape.StepParentShape(shape, (compositeShape?.Base.ToString() ?? "Custom texture from ItemWearableShapeSupplier") + $" defined in {stack.Class} {stack.Collectible.Code}", shapePathForLogging, api.World.Logger, (string texcode, AssetLocation tloc) =>
		{
			addTexture(capi, texcode, tloc, collectedTextures, texturePrefixCode, targetAtlas);
		});
		if (compositeShape?.Overlays != null)
		{
			CompositeShape[] overlays = compositeShape.Overlays;
			foreach (CompositeShape compositeShape2 in overlays)
			{
				Shape shape2 = Shape.TryGet(api, compositeShape2.Base.CopyWithPathPrefixAndAppendixOnce("shapes/", ".json"));
				if (shape2 == null)
				{
					api.World.Logger.Warning("Entity attachable shape {0} overlay {4} defined in {1} {2} not found or errored, was supposed to be at {3}. Shape will be invisible.", compositeShape.Base, stack.Class, stack.Collectible.Code, assetLocation, compositeShape2.Base);
					continue;
				}
				shape2.SubclassForStepParenting(texturePrefixCode, damageEffect);
				if (capi != null)
				{
					iatta.CollectTextures(stack, shape2, texturePrefixCode, dictionary);
				}
				applyStepParentOverrides(overrideStepParent, shape2);
				entityShape.StepParentShape(shape2, compositeShape2.Base.ToShortString(), shapePathForLogging, api.Logger, (string texcode, AssetLocation tloc) =>
				{
					addTexture(capi, texcode, tloc, collectedTextures, texturePrefixCode, targetAtlas);
				});
			}
		}
		if (capi != null)
		{
			foreach (KeyValuePair<string, CompositeTexture> item in dictionary)
			{
				CompositeTexture compositeTexture = (collectedTextures[item.Key] = item.Value.Clone());
				CompositeTexture compositeTexture3 = compositeTexture;
				targetAtlas.GetOrInsertTexture(compositeTexture3, out var textureSubId, out var _);
				compositeTexture3.Baked.TextureSubId = textureSubId;
			}
		}
		return entityShape;
	}

	public static void applyStepParentOverrides(Dictionary<string, StepParentElementTo> overrideStepParent, Shape gearShape)
	{
		if (overrideStepParent == null)
		{
			return;
		}
		overrideStepParent.TryGetValue("", out var value);
		ShapeElement[] elements = gearShape.Elements;
		foreach (ShapeElement shapeElement in elements)
		{
			StepParentElementTo value2;
			if (shapeElement.StepParentName == null || shapeElement.StepParentName.Length == 0)
			{
				shapeElement.StepParentName = value.ElementName;
			}
			else if (overrideStepParent.TryGetValue(shapeElement.StepParentName, out value2))
			{
				shapeElement.StepParentName = value2.ElementName;
			}
		}
	}

	public static void addTexture(ICoreClientAPI capi, string texcode, AssetLocation tloc, IDictionary<string, CompositeTexture> textures, string texturePrefixCode, ITextureAtlasAPI targetAtlas)
	{
		if (capi != null)
		{
			CompositeTexture compositeTexture = new CompositeTexture(tloc);
			if (textures != null)
			{
				textures[texturePrefixCode + texcode] = compositeTexture;
			}
			compositeTexture.Bake(capi.Assets);
			targetAtlas.GetOrInsertTexture(compositeTexture.Baked.TextureFilenames[0], out var textureSubId, out var _);
			compositeTexture.Baked.TextureSubId = textureSubId;
		}
	}

	public override void OnLoadCollectibleMappings(IWorldAccessor worldForNewMappings, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, bool resolveImports)
	{
		container.OnLoadCollectibleMappings(worldForNewMappings, oldBlockIdMapping, oldItemIdMapping, 0, resolveImports);
	}

	public override void OnStoreCollectibleMappings(Dictionary<int, AssetLocation> blockIdMapping, Dictionary<int, AssetLocation> itemIdMapping)
	{
		container.OnStoreCollectibleMappings(blockIdMapping, itemIdMapping);
	}

	public override void FromBytes(bool isSync)
	{
		loadInv();
	}

	protected virtual void loadInv()
	{
		if (Inventory != null)
		{
			container.FromTreeAttributes(entity.WatchedAttributes, entity.World);
			entity.MarkShapeModified();
		}
	}

	public override void ToBytes(bool forClient)
	{
		storeInv();
	}

	public virtual void storeInv()
	{
		container.ToTreeAttributes(entity.WatchedAttributes);
		entity.WatchedAttributes.MarkPathDirty(InventoryClassName);
		entity.World.BlockAccessor.GetChunkAtBlockPos(entity.Pos.AsBlockPos)?.MarkModified();
	}

	public override bool TryGiveItemStack(ItemStack itemstack, ref EnumHandling handling)
	{
		ItemSlot itemSlot = new DummySlot(null);
		itemSlot.Itemstack = itemstack.Clone();
		ItemStackMoveOperation op = new ItemStackMoveOperation(entity.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, itemstack.StackSize);
		if (Inventory != null)
		{
			WeightedSlot bestSuitedSlot = Inventory.GetBestSuitedSlot(itemSlot, null, new List<ItemSlot>());
			if (bestSuitedSlot.weight > 0f)
			{
				itemSlot.TryPutInto(bestSuitedSlot.slot, ref op);
				itemstack.StackSize -= op.MovedQuantity;
				entity.WatchedAttributes.MarkAllDirty();
				return op.MovedQuantity > 0;
			}
		}
		if ((entity as EntityAgent)?.LeftHandItemSlot?.Inventory != null)
		{
			WeightedSlot weightedSlot = (entity as EntityAgent)?.LeftHandItemSlot.Inventory.GetBestSuitedSlot(itemSlot, null, new List<ItemSlot>());
			if (weightedSlot.weight > 0f)
			{
				itemSlot.TryPutInto(weightedSlot.slot, ref op);
				itemstack.StackSize -= op.MovedQuantity;
				entity.WatchedAttributes.MarkAllDirty();
				return op.MovedQuantity > 0;
			}
		}
		return false;
	}

	public override void OnEntityDeath(DamageSource damageSourceForDeath)
	{
		base.OnEntityDeath(damageSourceForDeath);
		if (dropContentsOnDeath)
		{
			Inventory.DropAll(entity.Pos.XYZ);
		}
	}
}
