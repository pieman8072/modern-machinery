using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Datastructures;

namespace Vintagestory.API.Common.Entities;

public abstract class EntitySidedProperties
{
	/// <summary>
	/// The attributes of the entity type.
	/// </summary>
	public ITreeAttribute Attributes;

	/// <summary>
	/// Entity type behaviors
	/// </summary>
	public JsonObject[] BehaviorsAsJsonObj;

	/// <summary>
	/// When this property is attached to an entity - the behaviors attached of entity.
	/// <br />To modify this list, please call Entity.AddBehavior() or Entity.RemoveBehavior()
	/// </summary>
	public List<EntityBehavior> Behaviors = new List<EntityBehavior>();

	public EntitySidedProperties(JsonObject[] behaviors, Dictionary<string, JsonObject> commonConfigs)
	{
		BehaviorsAsJsonObj = new JsonObject[behaviors.Length];
		int num = 0;
		foreach (JsonObject jsonObject in behaviors)
		{
			if (!jsonObject["enabled"].AsBool(defaultValue: true))
			{
				continue;
			}
			string text = jsonObject["code"].AsString();
			if (text != null)
			{
				JsonObject original = jsonObject;
				if (commonConfigs != null && commonConfigs.ContainsKey(text))
				{
					JObject obj = commonConfigs[text].Token.DeepClone() as JObject;
					obj.Merge(jsonObject.Token as JObject);
					original = new JsonObject(obj);
				}
				BehaviorsAsJsonObj[num++] = new JsonObject_ReadOnly(original);
			}
		}
		if (num < behaviors.Length)
		{
			Array.Resize(ref BehaviorsAsJsonObj, num);
		}
	}

	public void loadBehaviors(Entity entity, EntityProperties properties, IWorldAccessor world)
	{
		if (BehaviorsAsJsonObj == null)
		{
			return;
		}
		Behaviors.Clear();
		for (int i = 0; i < BehaviorsAsJsonObj.Length; i++)
		{
			JsonObject jsonObject = BehaviorsAsJsonObj[i];
			string text = jsonObject["code"].AsString();
			if (world.ClassRegistry.GetEntityBehaviorClass(text) != null)
			{
				EntityBehavior entityBehavior = world.ClassRegistry.CreateEntityBehavior(entity, text);
				Behaviors.Add(entityBehavior);
				entityBehavior.FromBytes(isSync: false);
				entityBehavior.Initialize(properties, jsonObject);
			}
			else
			{
				world.Logger.Notification("Entity behavior {0} for entity {1} not found, will not load it.", text, properties.Code);
			}
		}
	}

	/// <summary>
	/// Use this to make a deep copy of these properties.
	/// </summary>
	/// <returns></returns>
	public abstract EntitySidedProperties Clone();
}
