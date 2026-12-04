using System;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace Vintagestory.API.Client;

/// <summary>
/// Represent a dynamically composed track made out of individual small pieces of music mixed together defined by specific rules
/// Requirements:
/// - Start/Stop Multiple Trackpieces
/// - Set their volumne dynamically
/// - Decide which Trackpieces to play
/// - Allow individual rules per Trackpiece
/// Specific examples:
/// - Play Thunder ambient only if thunderlevel above 10
///   - Thunder ambient volume based on thunderlevel (between 0.3 and 1.1?)
/// - Play Aquatic Drone only when y below 60
/// - Play Deep Drone only when y below 50
/// </summary>
[JsonObject(MemberSerialization.OptIn)]
public class CaveMusicTrack : IMusicTrack
{
	private Random rand = new Random();

	[JsonProperty]
	private MusicTrackPart[] Parts;

	private MusicTrackPart[] PartsShuffled;

	private int maxSimultaenousTracks = 3;

	private float simultaenousTrackChance = 0.01f;

	private float priority = 2f;

	private long activeUntilMs;

	private long cooldownUntilMs;

	private ICoreClientAPI capi;

	private IMusicEngine musicEngine;

	public static bool ShouldPlayCaveMusic = true;

	/// <summary>
	/// The name of the music track.
	/// </summary>
	public string Name
	{
		get
		{
			string text = "";
			for (int i = 0; i < Parts.Length; i++)
			{
				if (Parts[i].IsPlaying)
				{
					if (text.Length > 0)
					{
						text += ", ";
					}
					text += Parts[i].NowPlayingFile.GetName();
				}
			}
			return "Cave Mix (" + text + ")";
		}
	}

	/// <summary>
	/// When playing cave sounds, play between 4-10 minutes each time
	/// </summary>
	private double SessionPlayTime => 240.0 + 360.0 * rand.NextDouble();

	/// <summary>
	/// Is the track active?
	/// </summary>
	public bool IsActive
	{
		get
		{
			MusicTrackPart[] parts = Parts;
			foreach (MusicTrackPart musicTrackPart in parts)
			{
				if (musicTrackPart.IsPlaying || musicTrackPart.Loading)
				{
					return true;
				}
			}
			return false;
		}
	}

	/// <summary>
	/// The priority of the track.
	/// </summary>
	float IMusicTrack.Priority => priority;

	public string PositionString => "?";

	public float StartPriority => priority;

	/// <summary>
	/// Initializes the music track
	/// </summary>
	/// <param name="assetManager">the global Asset Manager</param>
	/// <param name="capi">The Core Client API</param>
	/// <param name="musicEngine"></param>
	public void Initialize(IAssetManager assetManager, ICoreClientAPI capi, IMusicEngine musicEngine)
	{
		this.capi = capi;
		this.musicEngine = musicEngine;
		PartsShuffled = new MusicTrackPart[Parts.Length];
		for (int i = 0; i < Parts.Length; i++)
		{
			AssetLocation[] array = (AssetLocation[])Parts[i].Files.Clone();
			Parts[i].ExpandFiles(assetManager);
			if (array.Length != 0 && Parts[i].Files.Length == 0)
			{
				capi.Logger.Warning("No files for cave music track part? Will not play anything (first file = {0}).", array[0]);
			}
			PartsShuffled[i] = Parts[i];
		}
	}

	/// <summary>
	/// Should the game play this track?
	/// </summary>
	/// <param name="props">The properties of the current track.</param>
	/// <param name="conds"></param>
	/// <param name="pos"></param>
	/// <returns>Do we play this track?</returns>
	public bool ShouldPlay(TrackedPlayerProperties props, ClimateCondition conds, BlockPos pos)
	{
		if (props.sunSlight > 3f || !ShouldPlayCaveMusic)
		{
			return false;
		}
		if (capi.World.ElapsedMilliseconds < cooldownUntilMs)
		{
			return false;
		}
		return true;
	}

	/// <summary>
	/// Starts playing the track.
	/// </summary>
	/// <param name="props">The properties of the current track.</param>
	public void BeginPlay(TrackedPlayerProperties props)
	{
		activeUntilMs = capi.World.ElapsedMilliseconds + (int)(SessionPlayTime * 1000.0);
	}

	/// <summary>
	/// Do we continue playing this track?
	/// </summary>
	/// <param name="dt">Delta time or Change in time</param>
	/// <param name="props">The properties of the current track.</param>
	/// <returns>Are we still playing or do we stop?</returns>
	public bool ContinuePlay(float dt, TrackedPlayerProperties props)
	{
		if (props.sunSlight > 3f || !ShouldPlayCaveMusic)
		{
			FadeOut(3f);
			return false;
		}
		if (activeUntilMs > 0 && capi.World.ElapsedMilliseconds >= activeUntilMs)
		{
			bool isActive = IsActive;
			if (!isActive)
			{
				activeUntilMs = 0L;
				MusicTrackPart[] parts = Parts;
				for (int i = 0; i < parts.Length; i++)
				{
					parts[i].Sound?.Dispose();
				}
			}
			return isActive;
		}
		int num = 0;
		for (int j = 0; j < Parts.Length; j++)
		{
			num += ((Parts[j].IsPlaying || Parts[j].Loading) ? 1 : 0);
		}
		GameMath.Shuffle(rand, PartsShuffled);
		for (int k = 0; k < PartsShuffled.Length; k++)
		{
			MusicTrackPart part = PartsShuffled[k];
			if (part.Files.Length == 0)
			{
				continue;
			}
			bool isPlaying = part.IsPlaying;
			bool flag = part.Applicable(capi.World, props);
			if (!isPlaying && part.Sound != null)
			{
				part.Sound.Dispose();
				part.Sound = null;
			}
			else if (isPlaying && !flag)
			{
				if (!part.Sound.IsFadingOut)
				{
					part.Sound.FadeOut(3f, (ILoadedSound sound) =>
					{
						part.Sound.Dispose();
						part.Sound = null;
					});
				}
			}
			else
			{
				if (!(!isPlaying & flag) || part.Loading || num >= maxSimultaenousTracks || (num != 0 && !(rand.NextDouble() < (double)simultaenousTrackChance)))
				{
					continue;
				}
				AssetLocation assetLocation = part.Files[rand.Next(part.Files.Length)];
				part.NowPlayingFile = assetLocation;
				part.Loading = true;
				musicEngine.LoadTrack(assetLocation, (ILoadedSound sound) =>
				{
					if (sound != null)
					{
						sound.Start();
						part.Sound = sound;
					}
					part.Loading = false;
				});
				part.StartedMs = capi.World.ElapsedMilliseconds;
				num++;
			}
		}
		return true;
	}

	/// <summary>
	/// Fade out the track to end.
	/// </summary>
	/// <param name="seconds">Seconds to fade out across.</param>
	/// <param name="onFadedOut">Delegate to have happen once the fade-out is done.</param>
	public void FadeOut(float seconds, Action onFadedOut = null)
	{
		bool flag = false;
		MusicTrackPart[] parts = Parts;
		foreach (MusicTrackPart part in parts)
		{
			if (part.IsPlaying)
			{
				part.Sound.FadeOut(seconds, (ILoadedSound sound) =>
				{
					sound.Dispose();
					part.Sound = null;
					onFadedOut?.Invoke();
				});
				flag = true;
			}
		}
		if (!flag)
		{
			cooldownUntilMs = capi.World.ElapsedMilliseconds + (long)(1000.0 * (120.0 + rand.NextDouble() * 5.0 * 60.0));
		}
	}

	/// <summary>
	/// Updates the volume of the track.
	/// </summary>
	public void UpdateVolume()
	{
		MusicTrackPart[] parts = Parts;
		foreach (MusicTrackPart musicTrackPart in parts)
		{
			if (musicTrackPart.IsPlaying)
			{
				musicTrackPart.Sound.SetVolume();
			}
		}
	}

	public void FastForward(float seconds)
	{
	}

	public void BeginSort()
	{
	}
}
