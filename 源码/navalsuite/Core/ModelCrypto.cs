using System;
using System.IO;
using System.Text;

namespace NavalSuite
{
    /// <summary>
    /// 模型文件加密（m14572）。
    ///
    /// 用途：白模导出时可选「模型加密」，生成 <c>.nsobj</c>（XXTEA + 每文件随机盐）。
    /// 这样导出的模型文件不能直接被 Blender/在线转换器打开，相当于「禁止直接上传、禁止被第三方打包」；
    /// 只有本插件自己的彩模导入（F11）能读回来。
    ///
    /// 设计：
    ///   * 不依赖 System.Security.Cryptography（Unity 的 Managed 引用里不保证有），
    ///     纯托管 XXTEA（block 4 字节，密钥 128 位，每文件随机 16 字节盐混进密钥）；
    ///   * 文件头 31 字节：magic "NSOBJ1" + 版本 + 盐 + 明文长度 + FNV1a 校验；
    ///   * 加密后仍是「.nsobj」单文件，不带 MTL/贴图（白模本来就只有几何）。
    ///
    /// 注意：这是「防误传/防直接打开」级别的保护，不是强密码学产品；密钥在插件里，
    /// 任何拿到插件二进制的人理论上都能还原（但普通用户/网盘预览/建模软件打不开）。
    /// </summary>
    internal static class ModelCrypto
    {
        /// <summary>加密模型使用的扩展名。</summary>
        internal const string Extension = ".nsobj";
        /// <summary>加密模型的文件头标识。</summary>
        internal const string Magic = "NSOBJ1";
        private const byte FormatVersion = 1;
        private const int SaltSize = 16;
        private const int HeaderSize = 6 + 1 + SaltSize + 4 + 4;
        private const int MaxPlainBytes = 256 * 1024 * 1024;
        private const uint Delta = 0x9E3779B9;

        /// <summary>固定主密钥（插件内置；改了以后旧的 .nsobj 就读不出来了）。</summary>
        private static readonly uint[] MasterKey = new uint[]
        {
            0x4E617653, 0x756C74u, 0x53756974u, 0x4E657673u, // "NavS" "ult" "Suit" "Nevs"
        };

        /// <summary>判断文件是否为 .nsobj 加密模型。</summary>
        internal static bool IsEncryptedFile(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                using (FileStream fs = File.OpenRead(path))
                {
                    if (fs.Length < HeaderSize) return false;
                    byte[] head = new byte[6];
                    int n = fs.Read(head, 0, 6);
                    return n == 6 && IsMagic(head);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>判断字节数据是否带加密文件头。</summary>
        internal static bool IsEncrypted(byte[] data)
        {
            if (data == null || data.Length < HeaderSize) return false;
            byte[] head = new byte[6];
            Array.Copy(data, head, 6);
            return IsMagic(head);
        }

        /// <summary>加密并写入模型文件。</summary>
        internal static void WriteEncrypted(string path, byte[] plain)
        {
            File.WriteAllBytes(path, Encrypt(plain));
        }

        /// <summary>读取模型文件，遇到加密内容时解密。</summary>
        internal static byte[] ReadAllDecrypted(string path, out string error)
        {
            error = null;
            try
            {
                byte[] raw = File.ReadAllBytes(path);
                if (!IsEncrypted(raw)) return raw;
                return Decrypt(raw, out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        /// <summary>把明文文本按行读出来：普通文本直接读，加密文件先解密再按行切。</summary>
        internal static string[] ReadAllLines(string path, out string error)
        {
            error = null;
            byte[] raw = ReadAllDecrypted(path, out error);
            if (raw == null) return new string[0];
            string text = new UTF8Encoding(false).GetString(raw);
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        /// <summary>加盐并用 TEA 加密，生成带文件头的密文。</summary>
        internal static byte[] Encrypt(byte[] plain)
        {
            if (plain == null) plain = new byte[0];
            byte[] salt = NewSalt();
            byte[] blocks = PadToWords(plain);
            uint[] words = BytesToWords(blocks);
            TeaEncrypt(words, MixKey(salt));
            byte[] cipher = WordsToBytes(words);

            byte[] outp = new byte[HeaderSize + cipher.Length];
            Buffer.BlockCopy(Encoding.ASCII.GetBytes(Magic), 0, outp, 0, 6);
            outp[6] = FormatVersion;
            Buffer.BlockCopy(salt, 0, outp, 7, SaltSize);
            WriteInt32(outp, 7 + SaltSize, plain.Length);
            WriteUInt32(outp, 7 + SaltSize + 4, Fnv1a(plain));
            Buffer.BlockCopy(cipher, 0, outp, HeaderSize, cipher.Length);
            return outp;
        }

        /// <summary>校验文件头并解密模型数据。</summary>
        internal static byte[] Decrypt(byte[] data, out string error)
        {
            error = null;
            if (data == null || data.Length < HeaderSize)
            {
                error = "文件太短，不是加密模型";
                return null;
            }
            if (!IsEncrypted(data))
            {
                error = "文件头不匹配（不是 .nsobj 加密模型）";
                return null;
            }
            if (data[6] != FormatVersion)
            {
                error = "加密模型版本不支持: " + data[6];
                return null;
            }

            int plainLen = ReadInt32(data, 7 + SaltSize);
            if (plainLen < 0 || plainLen > MaxPlainBytes)
            {
                error = "加密模型长度异常: " + plainLen;
                return null;
            }

            byte[] salt = new byte[SaltSize];
            Buffer.BlockCopy(data, 7, salt, 0, SaltSize);
            uint expect = ReadUInt32(data, 7 + SaltSize + 4);

            int cipherLen = data.Length - HeaderSize;
            if (cipherLen <= 0 || (cipherLen & 3) != 0)
            {
                error = "加密模型数据长度异常: " + cipherLen;
                return null;
            }

            byte[] cipher = new byte[cipherLen];
            Buffer.BlockCopy(data, HeaderSize, cipher, 0, cipherLen);
            uint[] words = BytesToWords(cipher);
            TeaDecrypt(words, MixKey(salt));
            byte[] padded = WordsToBytes(words);

            if (plainLen > padded.Length)
            {
                error = "解密失败（长度不足）";
                return null;
            }

            byte[] plain = new byte[plainLen];
            Buffer.BlockCopy(padded, 0, plain, 0, plainLen);
            if (Fnv1a(plain) != expect)
            {
                error = "解密失败（校验不匹配，文件可能被改动）";
                return null;
            }
            return plain;
        }

        // ============================ 内部 ============================

        private static bool IsMagic(byte[] head)
        {
            if (head == null || head.Length < 6) return false;
            for (int i = 0; i < 6; i++)
            {
                if (head[i] != (byte)Magic[i]) return false;
            }
            return true;
        }

        private static byte[] NewSalt()
        {
            byte[] salt = new byte[SaltSize];
            try
            {
                // 用时间 + 进程/线程 + 随机数混合，避免每台机器/每个文件相同的盐
                Random rng = new Random(Environment.TickCount ^ (int)(DateTime.Now.Ticks & 0x7FFFFFFF) ^ Guid.NewGuid().GetHashCode());
                rng.NextBytes(salt);
            }
            catch (Exception)
            {
                for (int i = 0; i < salt.Length; i++) salt[i] = (byte)(i * 37 + 11);
            }
            return salt;
        }

        private static uint[] MixKey(byte[] salt)
        {
            uint[] k = new uint[4];
            for (int i = 0; i < 4; i++)
            {
                uint s = (uint)(salt[i * 4] | (salt[i * 4 + 1] << 8) | (salt[i * 4 + 2] << 16) | (salt[i * 4 + 3] << 24));
                k[i] = MasterKey[i] ^ s;
            }
            return k;
        }

        /// <summary>补齐到 4 字节整数倍（补的值是补的字节数，读回时按长度截断）。</summary>
        private static byte[] PadToWords(byte[] plain)
        {
            int pad = (4 - (plain.Length & 3)) & 3;
            byte[] outp = new byte[plain.Length + pad];
            Buffer.BlockCopy(plain, 0, outp, 0, plain.Length);
            for (int i = 0; i < pad; i++) outp[plain.Length + i] = (byte)pad;
            return outp;
        }

        private static uint[] BytesToWords(byte[] b)
        {
            int n = (b.Length + 3) / 4;
            uint[] w = new uint[n];
            for (int i = 0; i < n; i++)
            {
                int p = i * 4;
                uint v = b[p];
                if (p + 1 < b.Length) v |= (uint)b[p + 1] << 8;
                if (p + 2 < b.Length) v |= (uint)b[p + 2] << 16;
                if (p + 3 < b.Length) v |= (uint)b[p + 3] << 24;
                w[i] = v;
            }
            return w;
        }

        private static byte[] WordsToBytes(uint[] w)
        {
            byte[] b = new byte[w.Length * 4];
            for (int i = 0; i < w.Length; i++)
            {
                b[i * 4] = (byte)w[i];
                b[i * 4 + 1] = (byte)(w[i] >> 8);
                b[i * 4 + 2] = (byte)(w[i] >> 16);
                b[i * 4 + 3] = (byte)(w[i] >> 24);
            }
            return b;
        }

        /// <summary>XXTEA 加密（要求至少 2 个 uint）。</summary>
        private static void TeaEncrypt(uint[] v, uint[] k)
        {
            int n = v.Length;
            if (n < 2) return;
            uint z = v[n - 1];
            uint y;
            uint sum = 0;
            uint e;
            int rounds = 6 + 52 / n;
            uint q = (uint)rounds;
            while (q-- > 0)
            {
                sum += Delta;
                e = (sum >> 2) & 3;
                for (int p = 0; p < n - 1; p++)
                {
                    y = v[p + 1];
                    z = v[p] += (((z >> 5) ^ (y << 2)) + ((y >> 3) ^ (z << 4))) ^ ((sum ^ y) + (k[(p & 3) ^ e] ^ z));
                }
                y = v[0];
                z = v[n - 1] += (((z >> 5) ^ (y << 2)) + ((y >> 3) ^ (z << 4))) ^ ((sum ^ y) + (k[((n - 1) & 3) ^ e] ^ z));
            }
        }

        private static void TeaDecrypt(uint[] v, uint[] k)
        {
            int n = v.Length;
            if (n < 2) return;
            uint y = v[0];
            uint z;
            uint e;
            uint sum = (uint)(6 + 52 / n) * Delta;
            uint q = (uint)(6 + 52 / n);
            while (q-- > 0)
            {
                e = (sum >> 2) & 3;
                for (int p = n - 1; p > 0; p--)
                {
                    z = v[p - 1];
                    y = v[p] -= (((z >> 5) ^ (y << 2)) + ((y >> 3) ^ (z << 4))) ^ ((sum ^ y) + (k[(p & 3) ^ e] ^ z));
                }
                z = v[n - 1];
                y = v[0] -= (((z >> 5) ^ (y << 2)) + ((y >> 3) ^ (z << 4))) ^ ((sum ^ y) + (k[0 ^ e] ^ z));
                sum -= Delta;
            }
        }

        private static uint Fnv1a(byte[] data)
        {
            uint h = 2166136261u;
            if (data != null)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    h ^= data[i];
                    h *= 16777619u;
                }
            }
            return h;
        }

        private static void WriteInt32(byte[] b, int off, int v)
        {
            b[off] = (byte)(v >> 24);
            b[off + 1] = (byte)(v >> 16);
            b[off + 2] = (byte)(v >> 8);
            b[off + 3] = (byte)v;
        }

        private static void WriteUInt32(byte[] b, int off, uint v)
        {
            b[off] = (byte)(v >> 24);
            b[off + 1] = (byte)(v >> 16);
            b[off + 2] = (byte)(v >> 8);
            b[off + 3] = (byte)v;
        }

        private static int ReadInt32(byte[] b, int off)
        {
            return (b[off] << 24) | (b[off + 1] << 16) | (b[off + 2] << 8) | b[off + 3];
        }

        private static uint ReadUInt32(byte[] b, int off)
        {
            return (uint)((b[off] << 24) | (b[off + 1] << 16) | (b[off + 2] << 8) | b[off + 3]);
        }
    }
}
