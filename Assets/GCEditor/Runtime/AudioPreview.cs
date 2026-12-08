using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;

namespace GCEditor
{
    sealed class AudioPreview : IDisposable
    {
        FMOD.System system;
        FMOD.ChannelGroup master;
        FMOD.Sound loadingSound, clickSound,beatSound,strongBeatSound;
        readonly List<FMOD.Channel> queuedBeats=new List<FMOD.Channel>();
        double[] beatTimes=Array.Empty<double>();
        bool[] beatAccents=Array.Empty<bool>();
        int nextBeat;
        public bool MetronomeEnabled;
        public float MetronomeVolume=.35f;
        public int ScheduledBeats {get;private set;}
        FMOD.Channel musicChannel;
        FMOD.DSP fft,meter;
        double lastAnalysis;
        readonly List<FMOD.Channel> queuedHits=new List<FMOD.Channel>();
        readonly bool silentOutput;
        int outputRate=48000, nextHit;
        uint blockLength=256;
        double[] hits=Array.Empty<double>();
        ulong startClock;
        double previewOrigin;
        float previewSpeed=1, clickGain;
        bool previewPlaying;
        public bool HitSound=true;
        public float HitVolume=2;
        public double CompensationMs;
        public FmodAudioClip Clip {get;private set;}
        public string Path {get;private set;}="";
        public string Error="";
        public bool Loading=>loadingSound.hasHandle();
        public float[] Peaks {get;private set;}
        float[] waveformData,pendingPeaks;
        int waveformFrame;
        public readonly float[] Spectrum=new float[128];
        float[] fftSamples=new float[1024];
        public bool SpectrumEnabled;
        public float Level {get;private set;}
        public double MixerLatencyMs {get;private set;}
        public int ScheduledHits {get;private set;}
        public string Backend=>"FMOD Core 2.02";
        public AudioPreview(Transform parent,bool silentOutput=false)
        {
            this.silentOutput=silentOutput;
            Try(()=>{EnsureOutput();EnsureClick();});
        }
        internal static void Check(FMOD.RESULT result)
        {
            if(result!=FMOD.RESULT.OK)throw new IOException("FMOD: "+FMOD.Error.String(result));
        }
        void Try(Action action)
        {
            try{action();}
            catch(Exception error) when(error is IOException||error is DllNotFoundException||error is EntryPointNotFoundException||error is BadImageFormatException)
            {Error=error.Message;}
        }
        void EnsureOutput()
        {
            if(system.hasHandle())return;
            Check(FMOD.Factory.System_Create(out system));
            try
            {
                if(silentOutput)Check(system.setOutput(FMOD.OUTPUTTYPE.NOSOUND));
                Check(system.setSoftwareFormat(48000,FMOD.SPEAKERMODE.STEREO,0));
                Check(system.setDSPBufferSize(256,3));
                Check(system.init(256,FMOD.INITFLAGS.NORMAL,IntPtr.Zero));
                Check(system.getMasterChannelGroup(out master));
                Check(system.getSoftwareFormat(out outputRate,out var mode,out var speakers));
                Check(system.getDSPBufferSize(out blockLength,out int blocks));
                MixerLatencyMs=blockLength*1000.0/outputRate*Math.Max(0,blocks-1.5);
            }
            catch{system.release();system.clearHandle();throw;}
        }
        ulong Clock()
        {
            if(!master.hasHandle())return 0;
            Check(master.getDSPClock(out ulong clock,out var parent));return clock;
        }
        public bool Playing=>previewPlaying;
        public double Milliseconds
        {
            get
            {
                if(!previewPlaying||!system.hasHandle())return previewOrigin;
                // Follow the audible DSP timeline, including the mixer queue and user calibration.
                double elapsed=((double)Clock()-startClock)*1000/outputRate-MixerLatencyMs-CompensationMs;
                return previewOrigin+Math.Max(0,elapsed)*previewSpeed;
            }
        }
        public void SetHits(IEnumerable<double> times)
            =>hits=times.Where(t=>!double.IsNaN(t)&&!double.IsInfinity(t)).Distinct().OrderBy(t=>t).ToArray();
        public void Load(string path)
        {
            ClearMusic();Error="";
            if(string.IsNullOrEmpty(path))return;
            Try(()=>{
                if(!File.Exists(path))throw new FileNotFoundException("找不到音频文件。",path);
                EnsureOutput();Path=System.IO.Path.GetFullPath(path);
                Check(system.createSound(Path,FMOD.MODE.CREATESAMPLE|FMOD.MODE.NONBLOCKING|FMOD.MODE.LOOP_OFF,out loadingSound));
            });
        }
        public void Tick()
        {
            Try(()=>{
                if(system.hasHandle())Check(system.update());
                if(Loading)
                {
                    Check(loadingSound.getOpenState(out var state,out var percent,out var starving,out var busy));
                    if(state==FMOD.OPENSTATE.ERROR)throw new IOException("FMOD 无法解码此音乐文件。");
                    if(state==FMOD.OPENSTATE.READY)
                    {
                        Clip=new FmodAudioClip(loadingSound);loadingSound.clearHandle();
                        if(previewPlaying)Play(Milliseconds,previewSpeed,volume);
                        waveformData=new float[(int)Math.Min((long)Clip.samples*Clip.channels,65536-65536%Clip.channels)];
                        pendingPeaks=new float[4096];waveformFrame=0;
                    }
                }
                TickWaveform();
                if(previewPlaying){ScheduleHits();ScheduleMetronome();}
                TickSpectrum();
            });
            if(!string.IsNullOrEmpty(Error)&&loadingSound.hasHandle())
            {loadingSound.release();loadingSound.clearHandle();}
        }
        void TickWaveform()
        {
            if(pendingPeaks==null||Clip==null)return;
            double deadline=Time.realtimeSinceStartupAsDouble+.002;
            do
            {
                if(!Clip.GetData(waveformData,waveformFrame))throw new IOException("无法读取 FMOD 音频波形。");
                int valid=(int)Math.Min(waveformData.Length,(long)(Clip.samples-waveformFrame)*Clip.channels);
                long count=(long)Clip.samples*Clip.channels;
                for(int i=0;i<valid;i++)
                {
                    int bin=Math.Min(4095,(int)(((long)waveformFrame*Clip.channels+i)*4096/count));
                    pendingPeaks[bin]=Math.Max(pendingPeaks[bin],Math.Abs(waveformData[i]));
                }
                waveformFrame+=valid/Clip.channels;
                if(waveformFrame>=Clip.samples)
                {Peaks=pendingPeaks;pendingPeaks=null;waveformData=null;return;}
            }while(Time.realtimeSinceStartupAsDouble<deadline);
        }
        void TickSpectrum()
        {
            double now=Time.realtimeSinceStartupAsDouble;
            if(now-lastAnalysis<1.0/30)return;lastAnalysis=now;
            Level*=.88f;
            if(meter.hasHandle()&&meter.getMeteringInfo(IntPtr.Zero,out var info)==FMOD.RESULT.OK)
                for(int i=0;i<info.numchannels;i++)Level=Math.Max(Level,info.peaklevel[i]);
            if(fft.hasHandle())
            {
                fft.setBypass(!SpectrumEnabled);
                if(SpectrumEnabled&&previewPlaying&&fft.getParameterData((int)FMOD.DSP_FFT.SPECTRUMDATA,out var ptr,out var size)==FMOD.RESULT.OK&&ptr!=IntPtr.Zero)
                {
                    int length=Marshal.ReadInt32(ptr),channels=Marshal.ReadInt32(ptr,4);
                    if(channels>0&&length>=fftSamples.Length)
                    {
                        Marshal.Copy(Marshal.ReadIntPtr(ptr,8),fftSamples,0,fftSamples.Length);
                        for(int i=0;i<Spectrum.Length;i++)
                        {
                            int first=Math.Max(1,(int)Math.Pow(1024,i/(double)Spectrum.Length));
                            int last=Math.Min(1024,Math.Max(first+1,(int)Math.Pow(1024,(i+1)/(double)Spectrum.Length)));
                            float magnitude=0;for(int bin=first;bin<last;bin++)magnitude=Math.Max(magnitude,fftSamples[bin]);
                            Spectrum[i]=Math.Max(magnitude,Spectrum[i]*.8f);
                        }
                        return;
                    }
                }
            }
            for(int i=0;i<Spectrum.Length;i++)Spectrum[i]*=.8f;
        }
        void EnsureClick()
        {
            float volume=float.IsNaN(HitVolume)||float.IsInfinity(HitVolume)?2:Mathf.Clamp(HitVolume,0,3);
            float gain=Math.Max(1,volume);
            if(clickSound.hasHandle()&&gain==clickGain)return;
            StopHits();
            ResetHitCursor();
            if(clickSound.hasHandle()){clickSound.release();clickSound.clearHandle();}
            var samples=BoostedHitSoundSamples(48000,gain);
            var bytes=new byte[samples.Length*4];Buffer.BlockCopy(samples,0,bytes,0,bytes.Length);
            var info=new FMOD.CREATESOUNDEXINFO{cbsize=Marshal.SizeOf<FMOD.CREATESOUNDEXINFO>(),length=(uint)bytes.Length,
                numchannels=1,defaultfrequency=48000,format=FMOD.SOUND_FORMAT.PCMFLOAT};
            Check(system.createSound(bytes,FMOD.MODE.OPENMEMORY|FMOD.MODE.OPENRAW|FMOD.MODE.CREATESAMPLE|FMOD.MODE.LOOP_OFF,ref info,out clickSound));
            clickGain=gain;
        }
        public void SetMetronome(double[] times,bool[] accents)
        {
            StopMetronome();beatTimes=times;beatAccents=accents;
            nextBeat=previewPlaying?LowerBound(times,previewOrigin+((double)Clock()-startClock)*1000/outputRate*previewSpeed):0;
        }
        internal static int LowerBound(double[] times,double time)
        {
            int low=0,high=times.Length;
            while(low<high){int middle=low+(high-low)/2;if(times[middle]<time)low=middle+1;else high=middle;}
            return low;
        }
        void EnsureMetronome()
        {
            if(beatSound.hasHandle())return;
            FMOD.Sound Make(float frequency,float duration)
            {
                int count=(int)(48000*duration);var data=new float[count];
                for(int i=0;i<count;i++)data[i]=(float)(Math.Sin(2*Math.PI*frequency*i/48000)*Math.Exp(-i/(48000*.006))*.7);
                var bytes=new byte[count*4];Buffer.BlockCopy(data,0,bytes,0,bytes.Length);
                var info=new FMOD.CREATESOUNDEXINFO{cbsize=Marshal.SizeOf<FMOD.CREATESOUNDEXINFO>(),length=(uint)bytes.Length,
                    numchannels=1,defaultfrequency=48000,format=FMOD.SOUND_FORMAT.PCMFLOAT};
                Check(system.createSound(bytes,FMOD.MODE.OPENMEMORY|FMOD.MODE.OPENRAW|FMOD.MODE.CREATESAMPLE|FMOD.MODE.LOOP_OFF,ref info,out var sound));return sound;
            }
            beatSound=Make(1100,.03f);strongBeatSound=Make(1800,.04f);
        }
        void StopMetronome(){foreach(var channel in queuedBeats)channel.stop();queuedBeats.Clear();}
        void ScheduleMetronome()
        {
            if(!MetronomeEnabled)
            {
                StopMetronome();nextBeat=LowerBound(beatTimes,previewOrigin+((double)Clock()-startClock)*1000/outputRate*previewSpeed);return;
            }
            EnsureMetronome();ulong clock=Clock(),horizon=clock+(ulong)(outputRate*.5);
            queuedBeats.RemoveAll(channel=>channel.isPlaying(out bool active)!=FMOD.RESULT.OK||!active);
            while(nextBeat<beatTimes.Length)
            {
                ulong target=HitClock(beatTimes[nextBeat]);if(target>horizon)break;
                bool strong=nextBeat<beatAccents.Length&&beatAccents[nextBeat];nextBeat++;
                if(target<clock)continue;
                Check(system.playSound(strong?strongBeatSound:beatSound,default,true,out var channel));
                channel.setVolume(Mathf.Clamp01(MetronomeVolume));channel.setVolumeRamp(false);
                Check(channel.setDelay(target,0));Check(channel.setPaused(false));queuedBeats.Add(channel);ScheduledBeats++;
            }
        }
        public void PreviewHit()=>Try(()=>{
            EnsureOutput();EnsureClick();
            Check(system.playSound(clickSound,default,false,out var channel));
            channel.setVolume(Mathf.Clamp01(HitVolume));queuedHits.Add(channel);system.update();
        });
        void StopHits()
        {
            foreach(var channel in queuedHits)channel.stop();queuedHits.Clear();
        }
        void ScheduleHits()
        {
            if(!system.hasHandle())return;
            ulong clock=Clock();
            queuedHits.RemoveAll(channel=>channel.isPlaying(out bool active)!=FMOD.RESULT.OK||!active);
            if(!HitSound){StopHits();ResetHitCursor();return;}
            EnsureClick();
            ulong horizon=clock+(ulong)(outputRate*.5);
            while(nextHit<hits.Length)
            {
                ulong target=HitClock(hits[nextHit]);if(target>horizon)break;nextHit++;
                if(target<clock)continue; // Drop late judgements instead of a burst after a stalled frame.
                Check(system.playSound(clickSound,default,true,out var channel));
                channel.setVolume(Mathf.Clamp01(HitVolume));channel.setVolumeRamp(false);
                Check(channel.setDelay(target,0));Check(channel.setPaused(false));
                queuedHits.Add(channel);ScheduledHits++;
            }
        }
        void ResetHitCursor()
        {
            if(!previewPlaying)return;
            double time=previewOrigin+((double)Clock()-startClock)*1000/outputRate*previewSpeed;
            nextHit=Array.BinarySearch(hits,time);if(nextHit<0)nextHit=~nextHit;
        }
        ulong HitClock(double time)=> (ulong)Math.Max(0,startClock+(time-previewOrigin)/previewSpeed*outputRate/1000);
        public void TickHits(double now) { /* Scheduled ahead on the FMOD DSP clock in Tick, independent of frame judgement. */ }
        public void Play(double time,float speed,float volume)
        {
            Pause();Error="";this.volume=volume;
            Try(()=>{
                EnsureOutput();EnsureClick();if(MetronomeEnabled)EnsureMetronome();
                nextBeat=LowerBound(beatTimes,time);
                previewOrigin=time;previewSpeed=Mathf.Clamp(speed,.1f,4);startClock=Clock()+blockLength*2;
                nextHit=Array.BinarySearch(hits,time);if(nextHit<0)nextHit=~nextHit;
                if(Clip!=null&&time<Clip.length*1000)
                {
                    Check(system.playSound(Clip.Sound,default,true,out musicChannel));
                    Check(musicChannel.setPosition((uint)Math.Max(0,time*Clip.frequency/1000),FMOD.TIMEUNIT.PCM));
                    Check(musicChannel.setPitch(previewSpeed));Check(musicChannel.setVolume(volume));
                    musicChannel.setVolumeRamp(false);
                    ulong musicStart=startClock+(ulong)(Math.Max(0,-time)/previewSpeed*outputRate/1000);
                    Check(musicChannel.setDelay(musicStart,0));
                    if(!fft.hasHandle())
                    {
                        Check(system.createDSPByType(FMOD.DSP_TYPE.FFT,out fft));
                        fft.setParameterInt((int)FMOD.DSP_FFT.WINDOWSIZE,2048);
                        fft.setParameterInt((int)FMOD.DSP_FFT.WINDOWTYPE,(int)FMOD.DSP_FFT_WINDOW.HANNING);
                    }
                    Check(musicChannel.addDSP(0,fft));
                    Check(musicChannel.getDSP(FMOD.CHANNELCONTROL_DSP_INDEX.FADER,out meter));
                    meter.setMeteringEnabled(false,true);Check(musicChannel.setPaused(false));
                }
                previewPlaying=true;ScheduleHits();ScheduleMetronome();Check(system.update());
            });
        }
        public void Seek(double time)
        {
            if(previewPlaying){Play(time,previewSpeed,volume);return;}
            previewOrigin=time;Array.Clear(Spectrum,0,Spectrum.Length);
        }
        float volume=.8f;
        public void Pause()
        {
            if(previewPlaying)previewOrigin=Milliseconds;
            previewPlaying=false;StopHits();StopMetronome();
            if(musicChannel.hasHandle())
            {
                if(fft.hasHandle())musicChannel.removeDSP(fft);
                musicChannel.stop();musicChannel.clearHandle();meter.clearHandle();
            }
        }
        public void Invalidate()=>Pause();
        public void Volume(float value){volume=value;if(musicChannel.hasHandle())musicChannel.setVolume(value);}
        void ClearMusic()
        {
            Pause();
            if(loadingSound.hasHandle()){loadingSound.release();loadingSound.clearHandle();}
            Clip?.Dispose();Clip=null;Path="";Peaks=pendingPeaks=waveformData=null;waveformFrame=0;previewOrigin=0;
            Level=0;Array.Clear(Spectrum,0,Spectrum.Length);
        }
        public void Dispose()
        {
            ClearMusic();
            if(fft.hasHandle()){fft.release();fft.clearHandle();}
            if(clickSound.hasHandle()){clickSound.release();clickSound.clearHandle();}
            if(beatSound.hasHandle()){beatSound.release();beatSound.clearHandle();}
            if(strongBeatSound.hasHandle()){strongBeatSound.release();strongBeatSound.clearHandle();}
            if(system.hasHandle()){system.release();system.clearHandle();master.clearHandle();}
            Error="";
        }
        internal static (int first,int end) HitRange(IList<double> times,double previous,double now)
        {
            if(double.IsNaN(previous)||double.IsNaN(now)||double.IsInfinity(previous)||
                double.IsInfinity(now)||now<previous)return (0,0);
            // After a long stalled frame, only catch up recent judgements.
            if(now-previous>500)previous=now-100;
            int UpperBound(double time)
            {
                int low=0,high=times.Count;
                while(low<high)
                {
                    int mid=low+(high-low)/2;
                    if(times[mid]<=time)low=mid+1;else high=mid;
                }
                return low;
            }
            return (UpperBound(previous),UpperBound(now));
        }
        internal static float[] HitSoundSamples(int rate)
            =>BoostedHitSoundSamples(rate,2);
        internal static float[] BoostedHitSoundSamples(int rate,float gain)
        {
            if(rate<16000||rate>192000)throw new ArgumentOutOfRangeException(nameof(rate));
            if(float.IsNaN(gain)||float.IsInfinity(gain)||gain<1||gain>3)
                throw new ArgumentOutOfRangeException(nameof(gain));
            var samples=new float[(int)(rate*.04)];
            uint noise=0x7318ac29;
            double previousNoise=0;
            for(int i=0;i<samples.Length;i++)
            {
                double t=i/(double)rate;
                noise^=noise<<13;noise^=noise>>17;noise^=noise<<5;
                double nextNoise=noise/(double)uint.MaxValue*2-1;
                double attack=1-Math.Exp(-t/.00015);
                double tail=Math.Pow(1-i/(double)(samples.Length-1),2);
                // A short bright attack with a quiet body avoids a sustained electronic beep.
                double click=(Math.Sin(2*Math.PI*2800*t)*.24+
                    Math.Sin(2*Math.PI*4700*t)*.12)*Math.Exp(-t/.006);
                double body=Math.Sin(2*Math.PI*1700*t)*.16*Math.Exp(-t/.010);
                double transient=(nextNoise-previousNoise)*.08*Math.Exp(-t/.002);
                samples[i]=(float)((click+body+transient)*attack*tail);
                previousNoise=nextNoise;
            }
            float peak=samples.Max(v=>Math.Abs(v));
            if(peak>0)for(int i=0;i<samples.Length;i++)
            {
                double amplified=samples[i]*.9/peak*gain;
                samples[i]=(float)(.98*Math.Tanh(amplified/.98));
            }
            return samples;
        }
    }
}
