using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using NavalPerfKit.Config;
using Unity.Collections;
using UnityEngine;

namespace NavalPerfKit.Core;

public static class BoidCollisionBatcher
{
	private static readonly List<BoidCollisionCache.Entry> _boids = new List<BoidCollisionCache.Entry>(256);

	private const int RAYS_PER_BOID_FOR_OBSTACLE = 8;

	private static bool _probed;

	private static bool _spherecastAvailable;

	private static Vector3[] _directions;

	private static readonly Stopwatch _sw = new Stopwatch();

	private static float _logTimer;

	private static int _lastFixedFrame = -1;

	public static void Probe()
	{
		if (!_probed)
		{
			_probed = true;
			_spherecastAvailable = Type.GetType("UnityEngine.SpherecastCommand, UnityEngine.PhysicsModule") != null;
			Plugin.Log.LogInfo((object)("[BoidCollision] SpherecastCommand available = " + _spherecastAvailable));
		}
	}

	public static void RunBatch()
	{
		if (Time.frameCount == _lastFixedFrame)
		{
			return;
		}
		_lastFixedFrame = Time.frameCount;
		if (!PerfConfig.EnableBoidCollisionBatch.Value)
		{
			return;
		}
		if (!_probed)
		{
			Probe();
		}
		_sw.Restart();
		BoidCollisionCache.CollectAllBoids(_boids);
		if (_boids.Count == 0)
		{
			_sw.Stop();
			return;
		}
		int count = _boids.Count;
		int num = _boids.Count * 8;
		int num2 = count + num;
		NativeArray<RaycastCommand> commands = new NativeArray<RaycastCommand>(num2, Allocator.TempJob);
		NativeArray<RaycastHit> results = new NativeArray<RaycastHit>(num2, Allocator.TempJob);
		try
		{
			Vector3[] directions = GetDirections();
			for (int i = 0; i < _boids.Count; i++)
			{
				BoidCollisionCache.Entry entry = _boids[i];
				Boid_Entity boid = entry.Boid;
				Squadron squadron = entry.Squadron;
				if (!(boid == null) && !((UnityEngine.Object)(object)squadron == null))
				{
					float maxSpeed = squadron.BuffedStats.MaxSpeed;
					int layerMask = squadron.obstacleMask;
					commands[i] = new RaycastCommand(boid.targetPosition, boid.forward, maxSpeed, layerMask);
					int num3 = count + i * 8;
					for (int j = 0; j < 8; j++)
					{
						Vector3 direction = ((j < directions.Length) ? directions[j] : Vector3.forward);
						Vector3 direction2 = boid.transform.TransformDirection(direction);
						commands[num3 + j] = new RaycastCommand(boid.targetPosition, direction2, maxSpeed, layerMask);
					}
				}
			}
			RaycastCommand.ScheduleBatch(commands, results, PerfConfig.MinCommandsPerJob.Value).Complete();
			Plane plane = new Plane(Vector3.up, new Vector3(1f, 0f, 1f));
			for (int k = 0; k < _boids.Count; k++)
			{
				Boid_Entity boid2 = _boids[k].Boid;
				if (boid2 == null)
				{
					continue;
				}
				BoidCollisionCache.Result r = new BoidCollisionCache.Result
				{
					HasCollision = (results[k].distance > 0f)
				};
				int num4 = count + k * 8;
				for (int l = 0; l < 8; l++)
				{
					if (results[num4 + l].distance <= 0f)
					{
						Vector3 direction3 = ((l < directions.Length) ? directions[l] : Vector3.forward);
						Vector3 vector = boid2.transform.TransformDirection(direction3);
						if (!plane.Raycast(new Ray(boid2.targetPosition, vector), out var _))
						{
							r.SafeDirection = vector;
							r.SafeDirectionValid = true;
							break;
						}
					}
				}
				BoidCollisionCache.Set(boid2, r);
			}
		}
		finally
		{
			commands.Dispose();
			results.Dispose();
		}
		_sw.Stop();
		if (PerfConfig.LogDiagnostics.Value)
		{
			_logTimer += Time.fixedDeltaTime;
			if (_logTimer >= 1f)
			{
				_logTimer = 0f;
				Plugin.Log.LogInfo((object)$"[BoidCollision] boids={_boids.Count} cmds={num2} elapsed={_sw.Elapsed.TotalMilliseconds:F2}ms");
			}
		}
	}

	private static Vector3[] GetDirections()
	{
		if (_directions != null)
		{
			return _directions;
		}
		try
		{
			Type type = AccessTools.TypeByName("FlockingHelper");
			if (type != null)
			{
				FieldInfo fieldInfo = AccessTools.Field(type, "directions");
				if (fieldInfo != null)
				{
					_directions = fieldInfo.GetValue(null) as Vector3[];
				}
			}
		}
		catch
		{
		}
		if (_directions == null || _directions.Length == 0)
		{
			_directions = new Vector3[8]
			{
				Vector3.forward,
				Vector3.back,
				Vector3.left,
				Vector3.right,
				(Vector3.forward + Vector3.left).normalized,
				(Vector3.forward + Vector3.right).normalized,
				(Vector3.back + Vector3.left).normalized,
				(Vector3.back + Vector3.right).normalized
			};
		}
		return _directions;
	}
}
