using UnityEngine;

namespace FrontierUnbound;

internal sealed class MainThreadRunner : MonoBehaviour
{
	private static MainThreadRunner _inst;

	public static MainThreadRunner Instance
	{
		get
		{
			if (_inst == null)
			{
				GameObject gameObject = new GameObject("[FrontierUnbound]Runner")
				{
					hideFlags = HideFlags.HideAndDontSave
				};
				Object.DontDestroyOnLoad(gameObject);
				_inst = gameObject.AddComponent<MainThreadRunner>();
			}
			return _inst;
		}
	}

	private void Update()
	{
		AsyncDispatcher.DrainMain();
	}
}
