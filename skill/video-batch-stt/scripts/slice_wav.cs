using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SliceWav
{
    internal static class Program
    {
        private const int SampleRate = 16000;
        private const int BytesPerSec = SampleRate * 2;
        private const int FrameSamples = 320; // 20ms @ 16kHz
        private const int FrameBytes = FrameSamples * 2; // 640 bytes
        private const int FramesPerSec = 50;
        private const double ActiveSecEnergyThreshold = 60.0;

        private const uint MF_VERSION = 0x00020070;
        private const uint MFSTARTUP_LITE = 1;
        private const uint MF_SOURCE_READER_ALL_STREAMS = 0xFFFFFFFE;
        private const uint MF_SOURCE_READER_FIRST_AUDIO_STREAM = 0xFFFFFFFD;
        private const uint MF_SOURCE_READERF_ENDOFSTREAM = 0x00000002;

        private static readonly Guid MF_MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid MF_MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        private static readonly Guid MFMediaType_Audio = new Guid("73647561-0000-0010-8000-00aa00389b71");
        private static readonly Guid MFAudioFormat_PCM = new Guid("00000001-0000-0010-8000-00aa00389b71");

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFStartup(uint version, uint dwFlags);

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFShutdown();

        [DllImport("mfplat.dll", ExactSpelling = true)]
        private static extern int MFCreateMediaType(out IMFMediaType ppMFType);

        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int MFCreateSourceReaderFromURL(
            [MarshalAs(UnmanagedType.LPWStr)] string pwszURL,
            IntPtr pAttributes,
            out IMFSourceReader ppSourceReader);

        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFAttributes
        {
            [PreserveSig] int GetItem(ref Guid guidKey, IntPtr pValue);
            [PreserveSig] int GetItemType(ref Guid guidKey, out int pType);
            [PreserveSig] int CompareItem(ref Guid guidKey, IntPtr value, out bool pbResult);
            [PreserveSig] int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
            [PreserveSig] int GetUINT32(ref Guid guidKey, out uint punValue);
            [PreserveSig] int GetUINT64(ref Guid guidKey, out ulong punValue);
            [PreserveSig] int GetDouble(ref Guid guidKey, out double pfValue);
            [PreserveSig] int GetGUID(ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] int GetStringLength(ref Guid guidKey, out uint pcchLength);
            [PreserveSig] int GetString(ref Guid guidKey, [Out] StringBuilder pwszValue, uint cchBufSize, out uint pcchLength);
            [PreserveSig] int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] int GetBlob(ref Guid guidKey, [Out] byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
            [PreserveSig] int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] int GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int SetItem(ref Guid guidKey, IntPtr value);
            [PreserveSig] int DeleteItem(ref Guid guidKey);
            [PreserveSig] int DeleteAllItems();
            [PreserveSig] int SetUINT32(ref Guid guidKey, uint unValue);
            [PreserveSig] int SetUINT64(ref Guid guidKey, ulong unValue);
            [PreserveSig] int SetDouble(ref Guid guidKey, double fValue);
            [PreserveSig] int SetGUID(ref Guid guidKey, ref Guid guidValue);
            [PreserveSig] int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] int SetBlob(ref Guid guidKey, [In] byte[] pBuf, uint cbBufSize);
            [PreserveSig] int SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
            [PreserveSig] int LockStore();
            [PreserveSig] int UnlockStore();
            [PreserveSig] int GetCount(out uint pcItems);
            [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] int CopyAllItems(IMFAttributes pDest);
        }

        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaType : IMFAttributes
        {
            [PreserveSig] new int GetItem(ref Guid guidKey, IntPtr pValue);
            [PreserveSig] new int GetItemType(ref Guid guidKey, out int pType);
            [PreserveSig] new int CompareItem(ref Guid guidKey, IntPtr value, out bool pbResult);
            [PreserveSig] new int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
            [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
            [PreserveSig] new int GetUINT64(ref Guid guidKey, out ulong punValue);
            [PreserveSig] new int GetDouble(ref Guid guidKey, out double pfValue);
            [PreserveSig] new int GetGUID(ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] new int GetStringLength(ref Guid guidKey, out uint pcchLength);
            [PreserveSig] new int GetString(ref Guid guidKey, [Out] StringBuilder pwszValue, uint cchBufSize, out uint pcchLength);
            [PreserveSig] new int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] new int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] new int GetBlob(ref Guid guidKey, [Out] byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
            [PreserveSig] new int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] new int GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
            [PreserveSig] new int SetItem(ref Guid guidKey, IntPtr value);
            [PreserveSig] new int DeleteItem(ref Guid guidKey);
            [PreserveSig] new int DeleteAllItems();
            [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
            [PreserveSig] new int SetUINT64(ref Guid guidKey, ulong unValue);
            [PreserveSig] new int SetDouble(ref Guid guidKey, double fValue);
            [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
            [PreserveSig] new int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] new int SetBlob(ref Guid guidKey, [In] byte[] pBuf, uint cbBufSize);
            [PreserveSig] new int SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
            [PreserveSig] new int LockStore();
            [PreserveSig] new int UnlockStore();
            [PreserveSig] new int GetCount(out uint pcItems);
            [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] new int CopyAllItems(IMFAttributes pDest);
        }

        [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
            [PreserveSig] int Unlock();
            [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
            [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
            [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSample : IMFAttributes
        {
            [PreserveSig] new int GetItem(ref Guid guidKey, IntPtr pValue);
            [PreserveSig] new int GetItemType(ref Guid guidKey, out int pType);
            [PreserveSig] new int CompareItem(ref Guid guidKey, IntPtr value, out bool pbResult);
            [PreserveSig] new int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
            [PreserveSig] new int GetUINT32(ref Guid guidKey, out uint punValue);
            [PreserveSig] new int GetUINT64(ref Guid guidKey, out ulong punValue);
            [PreserveSig] new int GetDouble(ref Guid guidKey, out double pfValue);
            [PreserveSig] new int GetGUID(ref Guid guidKey, out Guid pguidValue);
            [PreserveSig] new int GetStringLength(ref Guid guidKey, out uint pcchLength);
            [PreserveSig] new int GetString(ref Guid guidKey, [Out] StringBuilder pwszValue, uint cchBufSize, out uint pcchLength);
            [PreserveSig] new int GetAllocatedString(ref Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
            [PreserveSig] new int GetBlobSize(ref Guid guidKey, out uint pcbBlobSize);
            [PreserveSig] new int GetBlob(ref Guid guidKey, [Out] byte[] pBuf, uint cbBufSize, out uint pcbBlobSize);
            [PreserveSig] new int GetAllocatedBlob(ref Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
            [PreserveSig] new int GetUnknown(ref Guid guidKey, ref Guid riid, out IntPtr ppv);
            [PreserveSig] new int SetItem(ref Guid guidKey, IntPtr value);
            [PreserveSig] new int DeleteItem(ref Guid guidKey);
            [PreserveSig] new int DeleteAllItems();
            [PreserveSig] new int SetUINT32(ref Guid guidKey, uint unValue);
            [PreserveSig] new int SetUINT64(ref Guid guidKey, ulong unValue);
            [PreserveSig] new int SetDouble(ref Guid guidKey, double fValue);
            [PreserveSig] new int SetGUID(ref Guid guidKey, ref Guid guidValue);
            [PreserveSig] new int SetString(ref Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
            [PreserveSig] new int SetBlob(ref Guid guidKey, [In] byte[] pBuf, uint cbBufSize);
            [PreserveSig] new int SetUnknown(ref Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
            [PreserveSig] new int LockStore();
            [PreserveSig] new int UnlockStore();
            [PreserveSig] new int GetCount(out uint pcItems);
            [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
            [PreserveSig] new int CopyAllItems(IMFAttributes pDest);

            [PreserveSig] int GetSampleFlags(out uint pdwSampleFlags);
            [PreserveSig] int SetSampleFlags(uint dwSampleFlags);
            [PreserveSig] int GetSampleTime(out long phnsSampleTime);
            [PreserveSig] int SetSampleTime(long hnsSampleTime);
            [PreserveSig] int GetSampleDuration(out long phnsSampleDuration);
            [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
            [PreserveSig] int GetBufferCount(out uint pdwBufferCount);
            [PreserveSig] int GetBufferByIndex(uint dwIndex, out IMFMediaBuffer ppBuffer);
            [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer ppBuffer);
        }

        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSourceReader
        {
            [PreserveSig] int GetStreamSelection(uint dwStreamIndex, out bool pfSelected);
            [PreserveSig] int SetStreamSelection(uint dwStreamIndex, bool fSelected);
            [PreserveSig] int GetNativeMediaType(uint dwStreamIndex, uint dwMediaTypeIndex, out IMFMediaType ppMediaType);
            [PreserveSig] int GetCurrentMediaType(uint dwStreamIndex, out IMFMediaType ppMediaType);
            [PreserveSig] int SetCurrentMediaType(uint dwStreamIndex, IntPtr pdwReserved, IMFMediaType pMediaType);
            [PreserveSig] int SetCurrentPosition(ref Guid guidTimeFormat, IntPtr varPosition);
            [PreserveSig] int ReadSample(
                uint dwStreamIndex,
                uint dwControlFlags,
                out uint pdwActualStreamIndex,
                out uint pdwStreamFlags,
                out long pllTimestamp,
                out IMFSample ppSample);
            [PreserveSig] int Flush(uint dwStreamIndex);
            [PreserveSig] int GetServiceForStream(uint dwStreamIndex, ref Guid guidService, ref Guid riid, out IntPtr ppvObject);
            [PreserveSig] int GetPresentationAttribute(uint dwStreamIndex, ref Guid guidAttribute, IntPtr pvarAttribute);
        }

        private sealed class SliceInfo
        {
            public int Index;
            public long StartByte;
            public long EndByte;
            public double StartSec;
            public double EndSec;
            public double AvgEnergy;
            public int ActiveSec;
            public double MaxSecEnergy;
        }

        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            try
            {
                if (args.Length < 1)
                {
                    Console.Error.WriteLine("Usage: slice_wav plan <media> <targetSec> <planCsv> | dump <media> <planCsv> <outDir> <idx1> [idx2 ...]");
                    return 2;
                }
                string cmd = args[0].ToLowerInvariant();
                if (cmd == "plan" && args.Length >= 4)
                {
                    string media = args[1];
                    double targetSec = double.Parse(args[2], CultureInfo.InvariantCulture);
                    string planPath = args[3];
                    RunPlan(media, targetSec, planPath);
                    return 0;
                }
                if (cmd == "dump" && args.Length >= 5)
                {
                    string media = args[1];
                    string planPath = args[2];
                    string outDir = args[3];
                    HashSet<int> indices = new HashSet<int>();
                    for (int i = 4; i < args.Length; i++)
                    {
                        indices.Add(int.Parse(args[i], CultureInfo.InvariantCulture));
                    }
                    RunDump(media, planPath, outDir, indices);
                    return 0;
                }
                Console.Error.WriteLine("Invalid arguments.");
                return 2;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERROR: " + ex.Message);
                return 1;
            }
        }

        private static void StreamDecode(string filePath, Func<byte[], int, bool> onPcm)
        {
            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("Media file not found", filePath);
            }

            long emitted = 0;
            Func<byte[], int, bool> tracked = delegate(byte[] b, int n)
            {
                emitted += n;
                return onPcm(b, n);
            };

            Exception mfErr = null;
            try
            {
                StreamDecodeMediaFoundation(filePath, tracked);
                return;
            }
            catch (Exception ex)
            {
                if (emitted > 0)
                {
                    throw;
                }
                mfErr = ex;
            }

            try
            {
                StreamDecodeFfmpeg(filePath, tracked);
            }
            catch (Exception ffEx)
            {
                throw new InvalidOperationException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Audio decode failed. Media Foundation: {0}; ffmpeg fallback: {1}",
                        mfErr != null ? mfErr.Message : "N/A",
                        ffEx.Message));
            }
        }

        private static void StreamDecodeMediaFoundation(string filePath, Func<byte[], int, bool> onPcm)
        {
            int hr = MFStartup(MF_VERSION, MFSTARTUP_LITE);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);

            IMFSourceReader reader = null;
            IMFMediaType targetType = null;
            try
            {
                hr = MFCreateSourceReaderFromURL(filePath, IntPtr.Zero, out reader);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                reader.SetStreamSelection(MF_SOURCE_READER_ALL_STREAMS, false);
                hr = reader.SetStreamSelection(MF_SOURCE_READER_FIRST_AUDIO_STREAM, true);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                hr = MFCreateMediaType(out targetType);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                Guid major = MF_MT_MAJOR_TYPE;
                Guid audioMajor = MFMediaType_Audio;
                Guid sub = MF_MT_SUBTYPE;
                Guid pcmSub = MFAudioFormat_PCM;
                Guid chKey = MF_MT_AUDIO_NUM_CHANNELS;
                Guid srKey = MF_MT_AUDIO_SAMPLES_PER_SECOND;
                Guid bpsKey = MF_MT_AUDIO_BITS_PER_SAMPLE;

                targetType.SetGUID(ref major, ref audioMajor);
                targetType.SetGUID(ref sub, ref pcmSub);
                targetType.SetUINT32(ref chKey, 1);
                targetType.SetUINT32(ref srKey, (uint)SampleRate);
                targetType.SetUINT32(ref bpsKey, 16);

                hr = reader.SetCurrentMediaType(MF_SOURCE_READER_FIRST_AUDIO_STREAM, IntPtr.Zero, targetType);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                byte[] scratch = new byte[65536];
                while (true)
                {
                    uint actualStream, flags;
                    long ts;
                    IMFSample sample;
                    hr = reader.ReadSample(MF_SOURCE_READER_FIRST_AUDIO_STREAM, 0, out actualStream, out flags, out ts, out sample);
                    if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                    bool keepGoing = true;
                    if (sample != null)
                    {
                        IMFMediaBuffer buffer = null;
                        try
                        {
                            hr = sample.ConvertToContiguousBuffer(out buffer);
                            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                            IntPtr dataPtr;
                            uint maxLen, curLen;
                            hr = buffer.Lock(out dataPtr, out maxLen, out curLen);
                            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                            try
                            {
                                int n = (int)curLen;
                                if (n > 0)
                                {
                                    if (n > scratch.Length) scratch = new byte[n];
                                    Marshal.Copy(dataPtr, scratch, 0, n);
                                    keepGoing = onPcm(scratch, n);
                                }
                            }
                            finally
                            {
                                buffer.Unlock();
                            }
                        }
                        finally
                        {
                            if (buffer != null) Marshal.ReleaseComObject(buffer);
                            Marshal.ReleaseComObject(sample);
                        }
                    }

                    if (!keepGoing || (flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0)
                    {
                        break;
                    }
                }
            }
            finally
            {
                if (targetType != null) Marshal.ReleaseComObject(targetType);
                if (reader != null) Marshal.ReleaseComObject(reader);
                MFShutdown();
            }
        }

        private static void StreamDecodeFfmpeg(string filePath, Func<byte[], int, bool> onPcm)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = Environment.GetEnvironmentVariable("FFMPEG_BIN") ?? "ffmpeg";
            psi.Arguments = string.Format(CultureInfo.InvariantCulture, "-v error -i \"{0}\" -ac 1 -ar 16000 -f s16le -", filePath);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            using (Process p = Process.Start(psi))
            {
                System.Threading.Tasks.Task<string> errTask = p.StandardError.ReadToEndAsync();
                Stream stdout = p.StandardOutput.BaseStream;
                byte[] buf = new byte[65536];
                bool stoppedEarly = false;
                int n;
                while ((n = stdout.Read(buf, 0, buf.Length)) > 0)
                {
                    if (!onPcm(buf, n))
                    {
                        stoppedEarly = true;
                        try { if (!p.HasExited) p.Kill(); } catch { }
                        break;
                    }
                }
                string err = errTask.GetAwaiter().GetResult();
                p.WaitForExit();
                if (!stoppedEarly && p.ExitCode != 0)
                {
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? ("ffmpeg exit " + p.ExitCode) : err.Trim());
                }
            }
        }

        private static void RunPlan(string media, double targetSec, string planPath)
        {
            List<float> frameEnergies = new List<float>(350000);
            byte[] rem = new byte[FrameBytes];
            int remLen = 0;
            long totalBytes = 0;

            StreamDecode(media, delegate(byte[] buf, int count)
            {
                totalBytes += count;
                int off = 0;
                if (remLen > 0)
                {
                    int need = FrameBytes - remLen;
                    int take = Math.Min(need, count);
                    Buffer.BlockCopy(buf, 0, rem, remLen, take);
                    remLen += take;
                    off += take;
                    if (remLen == FrameBytes)
                    {
                        frameEnergies.Add(ComputeEnergy(rem, 0));
                        remLen = 0;
                    }
                }
                while (off + FrameBytes <= count)
                {
                    frameEnergies.Add(ComputeEnergy(buf, off));
                    off += FrameBytes;
                }
                if (off < count)
                {
                    int left = count - off;
                    Buffer.BlockCopy(buf, off, rem, 0, left);
                    remLen = left;
                }
                return true;
            });

            int totalFrames = frameEnergies.Count;
            if (totalFrames == 0)
            {
                throw new InvalidOperationException("No audio frames decoded from media file.");
            }

            double[] smooth = new double[totalFrames];
            double run = 0;
            const int win = 10; // 200ms smoothing window
            for (int i = 0; i < totalFrames; i++)
            {
                run += frameEnergies[i];
                if (i >= win) run -= frameEnergies[i - win];
                smooth[i] = run / Math.Min(i + 1, win);
            }

            double clampedTarget = Math.Max(30.0, Math.Min(600.0, targetSec));
            int targetFrames = (int)Math.Round(clampedTarget / 0.02);
            int searchRadius = Math.Min((int)Math.Round(20.0 / 0.02), targetFrames / 4);
            int minTailFrames = Math.Min((int)Math.Round(45.0 / 0.02), targetFrames / 3);

            List<SliceInfo> slices = new List<SliceInfo>();
            int cur = 0;
            int idx = 0;
            while (cur < totalFrames)
            {
                int remaining = totalFrames - cur;
                int next;
                if (remaining <= targetFrames + minTailFrames)
                {
                    next = totalFrames;
                }
                else
                {
                    int ideal = cur + targetFrames;
                    int lo = Math.Max(cur + targetFrames - searchRadius, cur + 500);
                    int hi = Math.Min(cur + targetFrames + searchRadius, totalFrames - minTailFrames);
                    int bestF = ideal;
                    double bestScore = double.MaxValue;
                    for (int f = lo; f <= hi; f++)
                    {
                        double distPenalty = Math.Abs(f - ideal) * 0.05;
                        double score = smooth[f] + distPenalty;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestF = f;
                        }
                    }
                    next = bestF;
                }

                double sumE = 0;
                int activeSec = 0;
                double maxSecE = 0;
                for (int f = cur; f < next; f += FramesPerSec)
                {
                    int secEnd = Math.Min(f + FramesPerSec, next);
                    double secSum = 0;
                    for (int j = f; j < secEnd; j++)
                    {
                        float e = frameEnergies[j];
                        sumE += e;
                        secSum += e;
                    }
                    double secAvg = secSum / (secEnd - f);
                    if (secAvg >= ActiveSecEnergyThreshold)
                    {
                        activeSec++;
                    }
                    if (secAvg > maxSecE)
                    {
                        maxSecE = secAvg;
                    }
                }
                double avgE = next > cur ? sumE / (next - cur) : 0;

                long sb = (long)cur * FrameBytes;
                long eb = (next == totalFrames) ? (totalBytes & ~1L) : (long)next * FrameBytes;

                SliceInfo s = new SliceInfo();
                s.Index = idx++;
                s.StartByte = sb;
                s.EndByte = eb;
                s.StartSec = Math.Round((double)sb / BytesPerSec, 2);
                s.EndSec = Math.Round((double)eb / BytesPerSec, 2);
                s.AvgEnergy = Math.Round(avgE, 1);
                s.ActiveSec = activeSec;
                s.MaxSecEnergy = Math.Round(maxSecE, 1);
                slices.Add(s);

                cur = next;
            }

            StringBuilder sbOut = new StringBuilder();
            sbOut.AppendLine("Index,StartByte,EndByte,StartSec,EndSec,AvgEnergy,ActiveSec,MaxSecEnergy");
            foreach (SliceInfo s in slices)
            {
                sbOut.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3:F2},{4:F2},{5:F1},{6},{7:F1}\r\n",
                    s.Index, s.StartByte, s.EndByte, s.StartSec, s.EndSec, s.AvgEnergy, s.ActiveSec, s.MaxSecEnergy);
            }
            string parentDir = Path.GetDirectoryName(planPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }
            File.WriteAllText(planPath, sbOut.ToString(), new UTF8Encoding(false));

            Console.WriteLine(string.Format(
                CultureInfo.InvariantCulture,
                "TOTAL_SEC={0:F2} SLICES={1}",
                (double)totalBytes / BytesPerSec,
                slices.Count));
        }

        private static float ComputeEnergy(byte[] buf, int off)
        {
            long sum = 0;
            for (int s = 0; s < FrameSamples; s += 2)
            {
                short val = (short)(buf[off + s * 2] | (buf[off + s * 2 + 1] << 8));
                int abs = val == short.MinValue ? 32768 : Math.Abs((int)val);
                sum += abs;
            }
            return (float)sum / (FrameSamples / 2);
        }

        private static List<SliceInfo> LoadPlan(string planPath)
        {
            List<SliceInfo> list = new List<SliceInfo>();
            string[] lines = File.ReadAllLines(planPath);
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (string.IsNullOrEmpty(line)) continue;
                string[] parts = line.Split(',');
                SliceInfo s = new SliceInfo();
                s.Index = int.Parse(parts[0], CultureInfo.InvariantCulture);
                s.StartByte = long.Parse(parts[1], CultureInfo.InvariantCulture);
                s.EndByte = long.Parse(parts[2], CultureInfo.InvariantCulture);
                s.StartSec = double.Parse(parts[3], CultureInfo.InvariantCulture);
                s.EndSec = double.Parse(parts[4], CultureInfo.InvariantCulture);
                s.AvgEnergy = double.Parse(parts[5], CultureInfo.InvariantCulture);
                if (parts.Length >= 8)
                {
                    s.ActiveSec = int.Parse(parts[6], CultureInfo.InvariantCulture);
                    s.MaxSecEnergy = double.Parse(parts[7], CultureInfo.InvariantCulture);
                }
                list.Add(s);
            }
            return list;
        }

        private static void WriteWavHeader(Stream fs, long pcmBytes)
        {
            byte[] h = new byte[44];
            Encoding.ASCII.GetBytes("RIFF").CopyTo(h, 0);
            BitConverter.GetBytes((uint)(36 + pcmBytes)).CopyTo(h, 4);
            Encoding.ASCII.GetBytes("WAVE").CopyTo(h, 8);
            Encoding.ASCII.GetBytes("fmt ").CopyTo(h, 12);
            BitConverter.GetBytes((uint)16).CopyTo(h, 16);
            BitConverter.GetBytes((ushort)1).CopyTo(h, 20);
            BitConverter.GetBytes((ushort)1).CopyTo(h, 22);
            BitConverter.GetBytes((uint)SampleRate).CopyTo(h, 24);
            BitConverter.GetBytes((uint)BytesPerSec).CopyTo(h, 28);
            BitConverter.GetBytes((ushort)2).CopyTo(h, 32);
            BitConverter.GetBytes((ushort)16).CopyTo(h, 34);
            Encoding.ASCII.GetBytes("data").CopyTo(h, 36);
            BitConverter.GetBytes((uint)pcmBytes).CopyTo(h, 40);
            fs.Write(h, 0, 44);
        }

        private static void RunDump(string media, string planPath, string outDir, HashSet<int> want)
        {
            List<SliceInfo> all = LoadPlan(planPath);
            List<SliceInfo> selected = new List<SliceInfo>();
            long maxEnd = 0;
            foreach (SliceInfo s in all)
            {
                if (want.Contains(s.Index))
                {
                    selected.Add(s);
                    if (s.EndByte > maxEnd) maxEnd = s.EndByte;
                }
            }
            if (selected.Count == 0) return;

            Directory.CreateDirectory(outDir);
            Dictionary<int, FileStream> streams = new Dictionary<int, FileStream>();
            Dictionary<int, long> written = new Dictionary<int, long>();
            try
            {
                foreach (SliceInfo s in selected)
                {
                    string wavPath = Path.Combine(outDir, string.Format(CultureInfo.InvariantCulture, "slice_{0:D3}.wav", s.Index));
                    FileStream fs = new FileStream(wavPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536);
                    WriteWavHeader(fs, s.EndByte - s.StartByte);
                    streams[s.Index] = fs;
                    written[s.Index] = 0;
                }

                long pos = 0;
                StreamDecode(media, delegate(byte[] buf, int count)
                {
                    long blockStart = pos;
                    long blockEnd = pos + count;
                    pos = blockEnd;

                    foreach (SliceInfo s in selected)
                    {
                        if (blockEnd <= s.StartByte || blockStart >= s.EndByte) continue;
                        long ovStart = Math.Max(blockStart, s.StartByte);
                        long ovEnd = Math.Min(blockEnd, s.EndByte);
                        int len = (int)(ovEnd - ovStart);
                        if (len > 0)
                        {
                            streams[s.Index].Write(buf, (int)(ovStart - blockStart), len);
                            written[s.Index] += len;
                        }
                    }

                    return pos < maxEnd;
                });

                foreach (SliceInfo s in selected)
                {
                    FileStream fs = streams[s.Index];
                    long actual = written[s.Index];
                    if (actual != (s.EndByte - s.StartByte))
                    {
                        fs.Seek(0, SeekOrigin.Begin);
                        WriteWavHeader(fs, actual);
                    }
                    fs.Flush();
                    Console.WriteLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "WROTE slice_{0:D3}.wav [{1:F2}s-{2:F2}s] bytes={3}",
                        s.Index, s.StartSec, s.EndSec, actual + 44));
                }
            }
            finally
            {
                foreach (FileStream fs in streams.Values)
                {
                    try { fs.Dispose(); } catch { }
                }
            }
        }
    }
}
