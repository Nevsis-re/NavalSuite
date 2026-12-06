using UnityEngine;

namespace FrontierUnbound;

public static class FrameBudget
{
	private static int _frame = -1;

	private static float _start;

	private static float _budget = 4f;

	public static float BudgetMs
	{
		get
		{
			return _budget;
		}
		set
		{
			_budget = Mathf.Max(0.1f, value);
		}
	}

	public static bool Exhausted
	{
		get
		{
			EnsureFrame();
			return (Time.realtimeSinceStartup - _start) * 1000f >= _budget;
		}
	}

	private static void EnsureFrame()
	{
		int frameCount = Time.frameCount;
		if (frameCount != _frame)
		{
			_frame = frameCount;
			_start = Time.realtimeSinceStartup;
		}
	}
}
