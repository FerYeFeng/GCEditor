using System;
using System.IO;
using System.Runtime.InteropServices;

namespace GCEditor
{
    sealed class FmodAudioClip : IDisposable
    {
        public FMOD.Sound Sound {get;private set;}
        public int samples {get;private set;}
        public int channels {get;private set;}
        public int frequency {get;private set;}
        public float length=>samples/(float)frequency;
        readonly FMOD.SOUND_FORMAT format;
        readonly int bytesPerSample;
        byte[] scratch=Array.Empty<byte>();
        public FmodAudioClip(FMOD.Sound sound)
        {
            Sound=sound;
            AudioPreview.Check(sound.getFormat(out var type,out format,out int channelCount,out int bits));
            AudioPreview.Check(sound.getDefaults(out float rate,out var priority));
            AudioPreview.Check(sound.getLength(out uint frames,FMOD.TIMEUNIT.PCM));
            if(frames==0||frames>int.MaxValue||channelCount<=0||rate<=0||bits%8!=0)
                throw new IOException("FMOD 音频格式或长度无效。");
            channels=channelCount;frequency=(int)Math.Round(rate);samples=(int)frames;bytesPerSample=bits/8;
            if(format!=FMOD.SOUND_FORMAT.PCM8&&format!=FMOD.SOUND_FORMAT.PCM16&&format!=FMOD.SOUND_FORMAT.PCM24&&
                format!=FMOD.SOUND_FORMAT.PCM32&&format!=FMOD.SOUND_FORMAT.PCMFLOAT)throw new IOException("FMOD PCM 格式不支持。");
        }
        public bool GetData(float[] destination,int frame)
        {
            if(!Sound.hasHandle()||destination==null||frame<0||frame>=samples)return false;
            int valid=(int)Math.Min(destination.Length,(long)(samples-frame)*channels);
            int bytes=checked(valid*bytesPerSample);
            if(scratch.Length<bytes)scratch=new byte[bytes];
            var result=Sound.@lock(checked((uint)((long)frame*channels*bytesPerSample)),(uint)bytes,
                out var first,out var second,out uint firstLength,out uint secondLength);
            if(result!=FMOD.RESULT.OK)return false;
            try
            {
                Marshal.Copy(first,scratch,0,(int)firstLength);
                if(secondLength>0)Marshal.Copy(second,scratch,(int)firstLength,(int)secondLength);
                for(int i=0,p=0;i<valid;i++,p+=bytesPerSample)
                    switch(format)
                    {
                        case FMOD.SOUND_FORMAT.PCM8:destination[i]=(scratch[p]-128)/128f;break;
                        case FMOD.SOUND_FORMAT.PCM16:destination[i]=(short)(scratch[p]|scratch[p+1]<<8)/32768f;break;
                        case FMOD.SOUND_FORMAT.PCM24:destination[i]=((scratch[p]|scratch[p+1]<<8|scratch[p+2]<<16)<<8>>8)/8388608f;break;
                        case FMOD.SOUND_FORMAT.PCM32:destination[i]=BitConverter.ToInt32(scratch,p)/2147483648f;break;
                        case FMOD.SOUND_FORMAT.PCMFLOAT:destination[i]=BitConverter.ToSingle(scratch,p);break;
                    }
                Array.Clear(destination,valid,destination.Length-valid);return true;
            }
            finally{Sound.unlock(first,second,firstLength,secondLength);}
        }
        public void Dispose(){if(Sound.hasHandle())Sound.release();Sound=default;}
    }
}
