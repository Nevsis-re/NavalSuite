using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace FrontierUnbound;

internal static class AsyncDispatcher
{
	private static readonly ConcurrentQueue<Action> _mainQueue = new ConcurrentQueue<Action>();

	public static void PostToMain(Action a)
	{
		if (a != null)
		{
			_mainQueue.Enqueue(a);
		}
	}

	public static void DrainMain()
	{
		int num = 0;
		Action result;
		while (_mainQueue.TryDequeue(out result))
		{
			try
			{
				result();
			}
			catch (Exception ex)
			{
				Plugin.Log.LogError((object)ex);
			}
			if (++num >= 256)
			{
				break;
			}
		}
	}

	public static void RunBackground(Action a)
	{
		Task.Run(() =>
		{
			try
			{
				a();
			}
			catch (Exception ex)
			{
				Plugin.Log.LogError((object)ex);
			}
		});
	}
}
