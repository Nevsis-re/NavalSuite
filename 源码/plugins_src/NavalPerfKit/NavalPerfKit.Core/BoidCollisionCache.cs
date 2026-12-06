using System.Collections.Generic;
using UnityEngine;

namespace NavalPerfKit.Core;

public static class BoidCollisionCache
{
	public struct Result
	{
		public bool HasCollision;

		public Vector3 SafeDirection;

		public bool SafeDirectionValid;
	}

	public struct Entry
	{
		public Boid_Entity Boid;

		public Squadron Squadron;
	}

	private static readonly Dictionary<Boid_Entity, Result> _cache = new Dictionary<Boid_Entity, Result>(256);

	public static void Clear()
	{
		_cache.Clear();
	}

	public static void Set(Boid_Entity boid, Result r)
	{
		_cache[boid] = r;
	}

	public static bool TryGet(Boid_Entity boid, out Result r)
	{
		return _cache.TryGetValue(boid, out r);
	}

	public static void CollectAllBoids(List<Entry> into)
	{
		into.Clear();
		RunTime_Manager instance = RunTime_Manager.instance;
		if (instance == null || instance.squadrons == null)
		{
			return;
		}
		for (int i = 0; i < instance.squadrons.Count; i++)
		{
			Squadron squadron = instance.squadrons[i];
			if ((Object)(object)squadron == null || squadron.boidList == null)
			{
				continue;
			}
			for (int j = 0; j < squadron.boidList.Count; j++)
			{
				Boid_Entity boid_Entity = squadron.boidList[j];
				if (boid_Entity != null)
				{
					into.Add(new Entry
					{
						Boid = boid_Entity,
						Squadron = squadron
					});
				}
			}
		}
	}
}
