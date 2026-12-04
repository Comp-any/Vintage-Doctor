using System;
using System.IO;
using Vintagestory.API.Common;
using csogg;
using csvorbis;

namespace Vintagestory.Client.NoObf;

public class OggDecoder
{
	private const int buffersize = 8192;

	[ThreadStatic]
	private static byte[] convbuffer;

	public AudioMetaData OggToWav(Stream ogg, IAsset asset)
	{
		AudioMetaData audioMetaData = new AudioMetaData(asset);
		audioMetaData.Loaded = 1;
		TextWriter textWriter = new StringWriter();
		Stream stream = null;
		MemoryStream memoryStream = null;
		stream = ogg;
		memoryStream = new MemoryStream();
		SyncState syncState = new SyncState();
		StreamState streamState = new StreamState();
		Page page = new OggPage();
		Packet op = new Packet();
		Info info = new Info();
		Comment comment = new Comment();
		DspState dspState = new DspState();
		csvorbis.Block block = new csvorbis.Block(dspState);
		int num = 0;
		syncState.init();
		int num2 = 0;
		int offset = syncState.buffer(4096);
		byte[] data = syncState.data;
		try
		{
			num = stream.Read(data, offset, 4096);
		}
		catch (Exception ex)
		{
			textWriter.WriteLine(LoggerBase.CleanStackTrace(ex.ToString()));
		}
		syncState.wrote(num);
		if (syncState.pageout(page) != 1)
		{
			if (num < 4096)
			{
				goto IL_04fd;
			}
			textWriter.WriteLine("Input does not appear to be an Ogg bitstream.");
		}
		streamState.init(page.serialno());
		info.init();
		comment.init();
		if (streamState.pagein(page) < 0)
		{
			textWriter.WriteLine("Error reading first page of Ogg bitstream data.");
		}
		if (streamState.packetout(op) != 1)
		{
			textWriter.WriteLine("Error reading initial header packet.");
		}
		if (info.synthesis_headerin(comment, op) < 0)
		{
			textWriter.WriteLine("This Ogg bitstream does not contain Vorbis audio data.");
		}
		int i = 0;
		while (i < 2)
		{
			while (i < 2)
			{
				switch (syncState.pageout(page))
				{
				case 1:
					streamState.pagein(page);
					for (; i < 2; info.synthesis_headerin(comment, op), i++)
					{
						switch (streamState.packetout(op))
						{
						case -1:
							textWriter.WriteLine("Corrupt secondary header.  Exiting.");
							continue;
						default:
							continue;
						case 0:
							break;
						}
						break;
					}
					continue;
				default:
					continue;
				case 0:
					break;
				}
				break;
			}
			offset = syncState.buffer(4096);
			data = syncState.data;
			try
			{
				num = stream.Read(data, offset, 4096);
			}
			catch (Exception ex2)
			{
				textWriter.WriteLine(LoggerBase.CleanStackTrace(ex2.ToString()));
			}
			if (num == 0 && i < 2)
			{
				textWriter.WriteLine("End of file before finding all Vorbis headers!");
			}
			syncState.wrote(num);
		}
		byte[][] user_comments = comment.user_comments;
		for (int j = 0; j < comment.user_comments.Length && user_comments[j] != null; j++)
		{
			textWriter.WriteLine(comment.getComment(j));
		}
		textWriter.WriteLine("\nBitstream is " + info.channels + " channel, " + info.rate + "Hz");
		textWriter.WriteLine("Encoded by: " + comment.getVendor() + "\n");
		audioMetaData.Channels = info.channels;
		audioMetaData.Rate = info.rate;
		int num3 = 4096 / info.channels;
		dspState.synthesis_init(info);
		block.init(dspState);
		float[][][] array = new float[1][][];
		int[] array2 = new int[info.channels];
		if (convbuffer == null)
		{
			convbuffer = new byte[8192];
		}
		while (num2 == 0)
		{
			while (num2 == 0)
			{
				switch (syncState.pageout(page))
				{
				case -1:
					textWriter.WriteLine("Corrupt or missing data in bitstream; continuing...");
					continue;
				default:
					streamState.pagein(page);
					while (true)
					{
						switch (streamState.packetout(op))
						{
						case -1:
							continue;
						default:
						{
							if (block.synthesis(op) == 0)
							{
								dspState.synthesis_blockin(block);
							}
							int num4;
							while ((num4 = dspState.synthesis_pcmout(array, array2)) > 0)
							{
								float[][] array3 = array[0];
								bool flag = false;
								int num5 = ((num4 < num3) ? num4 : num3);
								for (i = 0; i < info.channels; i++)
								{
									int num6 = i * 2;
									int num7 = array2[i];
									for (int k = 0; k < num5; k++)
									{
										int num8 = (int)((double)array3[i][num7 + k] * 32767.0);
										if (num8 > 32767)
										{
											num8 = 32767;
											flag = true;
										}
										if (num8 < -32768)
										{
											num8 = -32768;
											flag = true;
										}
										if (num8 < 0)
										{
											num8 |= 0x8000;
										}
										convbuffer[num6] = (byte)num8;
										convbuffer[num6 + 1] = (byte)((uint)num8 >> 8);
										num6 += 2 * info.channels;
									}
								}
								memoryStream.Write(convbuffer, 0, 2 * info.channels * num5);
								dspState.synthesis_read(num5);
							}
							continue;
						}
						case 0:
							break;
						}
						break;
					}
					if (page.eos() != 0)
					{
						num2 = 1;
					}
					continue;
				case 0:
					break;
				}
				break;
			}
			if (num2 == 0)
			{
				offset = syncState.buffer(4096);
				data = syncState.data;
				try
				{
					num = stream.Read(data, offset, 4096);
				}
				catch (Exception ex3)
				{
					textWriter.WriteLine(LoggerBase.CleanStackTrace(ex3.ToString()));
				}
				syncState.wrote(num);
				if (num == 0)
				{
					num2 = 1;
				}
			}
		}
		streamState.clear();
		block.clear();
		dspState.clear();
		info.clear();
		goto IL_04fd;
		IL_04fd:
		syncState.clear();
		stream.Close();
		audioMetaData.Pcm = memoryStream.ToArray();
		return audioMetaData;
	}
}
