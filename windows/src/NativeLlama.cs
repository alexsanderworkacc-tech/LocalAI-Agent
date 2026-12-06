using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LocalAI
{
    public static class LlamaInterop
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetDllDirectory(string lpPathName);

        [DllImport("ggml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void ggml_backend_load_all_from_path(byte[] dir_path);

        [DllImport("ggml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern UIntPtr ggml_backend_dev_count();

        [DllImport("ggml.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr ggml_backend_dev_get(UIntPtr index);

        [DllImport("ggml-base.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int ggml_backend_dev_type(IntPtr device);

        [DllImport("ggml-base.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void ggml_backend_dev_memory(IntPtr device, out UIntPtr free, out UIntPtr total);

        [DllImport("ggml-base.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr ggml_backend_cpu_buffer_type();

        [StructLayout(LayoutKind.Sequential)]
        public struct llama_model_tensor_buft_override
        {
            public IntPtr pattern;
            public IntPtr buft;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct llama_model_params
        {
            public IntPtr devices;
            public IntPtr tensor_buft_overrides;
            public int n_gpu_layers;
            public int split_mode;
            public int load_mode;
            public int lazy_mode;
            public int main_gpu;
            public IntPtr tensor_split;
            public IntPtr progress_callback;
            public IntPtr progress_callback_user_data;
            public IntPtr kv_overrides;
            public byte vocab_only;
            public byte check_tensors;
            public byte use_extra_bufts;
            public byte no_host;
            public byte no_alloc;
            public byte load_mtp;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct llama_context_params
        {
            public uint n_ctx, n_batch, n_ubatch, n_seq_max, n_rs_seq, n_outputs_max, n_outputs_max_per_seq;
            public int n_threads, n_threads_batch;
            public int ctx_type, rope_scaling_type, pooling_type, attention_type, flash_attn_type;
            public float rope_freq_base, rope_freq_scale, yarn_ext_factor, yarn_attn_factor, yarn_beta_fast, yarn_beta_slow;
            public uint yarn_orig_ctx;
            public IntPtr cb_eval, cb_eval_user_data;
            public int type_k, type_v;
            public UIntPtr moe_cache_size;
            public float moe_cache_cpu_share;
            public IntPtr abort_callback, abort_callback_data;
            public byte embeddings, offload_kqv, no_perf, op_offload, swa_full, kv_unified;
            public IntPtr samplers;
            public UIntPtr n_samplers;
            public IntPtr ctx_other;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct llama_batch
        {
            public int n_tokens;
            public IntPtr token;
            public IntPtr embd;
            public IntPtr pos;
            public IntPtr n_seq_id;
            public IntPtr seq_id;
            public IntPtr logits;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct llama_sampler_chain_params
        {
            public byte no_perf;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct mtmd_context_params
        {
            public byte use_gpu;
            public IntPtr device;
            public byte print_timings;
            public int n_threads;
            public IntPtr image_marker, media_marker;
            public int flash_attn_type;
            public byte warmup;
            public int image_min_tokens, image_max_tokens;
            public IntPtr cb_eval, cb_eval_user_data;
            public int batch_max_tokens;
            public IntPtr progress_callback, progress_callback_user_data;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct mtmd_input_text
        {
            public IntPtr text;
            public UIntPtr text_len;
            public byte add_special;
            public byte parse_special;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void llama_log_callback(int level, IntPtr text, IntPtr user_data);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate byte ggml_abort_callback(IntPtr user_data);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void llama_log_set(llama_log_callback cb, IntPtr user_data);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void llama_backend_init();

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void llama_backend_free();

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern llama_model_params llama_model_default_params();

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern llama_context_params llama_context_default_params();

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern llama_sampler_chain_params llama_sampler_chain_default_params();

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_model_load_from_file(byte[] path_model, llama_model_params mparams);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void llama_model_free(IntPtr model);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_init_from_model(IntPtr model, llama_context_params cparams);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void llama_free(IntPtr ctx);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void llama_set_abort_callback(IntPtr ctx, ggml_abort_callback cb, IntPtr data);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_model_get_vocab(IntPtr model);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int llama_vocab_n_tokens(IntPtr vocab);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool llama_vocab_is_eog(IntPtr vocab, int token);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern uint llama_n_ctx(IntPtr ctx);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern uint llama_n_batch(IntPtr ctx);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool llama_model_is_hybrid(IntPtr model);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool llama_model_is_recurrent(IntPtr model);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern UIntPtr llama_state_seq_get_size(IntPtr ctx, int seqId);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern UIntPtr llama_state_seq_get_data(IntPtr ctx, [Out] byte[] state, UIntPtr size, int seqId);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern UIntPtr llama_state_seq_set_data(IntPtr ctx, byte[] state, UIntPtr size, int seqId);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_get_memory(IntPtr ctx);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void llama_memory_clear(IntPtr mem, byte data);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool llama_memory_seq_rm(IntPtr mem, int seq_id, int p0, int p1);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int llama_tokenize(IntPtr vocab, IntPtr text, int text_len, [Out] int[] tokens, int n_tokens_max, byte add_special, byte parse_special);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int llama_token_to_piece(IntPtr vocab, int token, [Out] byte[] buf, int length, int lstrip, byte special);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern llama_batch llama_batch_init(int n_tokens, int embd, int n_seq_max);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void llama_batch_free(llama_batch batch);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int llama_decode(IntPtr ctx, llama_batch batch);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_sampler_chain_init(llama_sampler_chain_params sparams);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void llama_sampler_chain_add(IntPtr chain, IntPtr smpl);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_sampler_init_penalties(int n_vocab, int penalty_last_n, float penalty_repeat, float penalty_freq, float penalty_present);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_sampler_init_top_k(int k);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_sampler_init_top_p(float p, UIntPtr min_keep);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_sampler_init_min_p(float p, UIntPtr min_keep);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_sampler_init_temp(float t);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr llama_sampler_init_dist(uint seed);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int llama_sampler_sample(IntPtr smpl, IntPtr ctx, int idx);

        [DllImport("llama.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void llama_sampler_free(IntPtr smpl);

        // --- mtmd (Vision) ---
        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void mtmd_log_set(llama_log_callback cb, IntPtr user_data);

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern mtmd_context_params mtmd_context_params_default();

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr mtmd_init_from_file(byte[] mmproj_fname, IntPtr text_model, mtmd_context_params ctx_params);

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void mtmd_free(IntPtr ctx);

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool mtmd_support_vision(IntPtr ctx);

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr mtmd_default_marker();

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr mtmd_bitmap_init(uint nx, uint ny, IntPtr rgb_data);

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void mtmd_bitmap_free(IntPtr bitmap);

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr mtmd_input_chunks_init();

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void mtmd_input_chunks_free(IntPtr chunks);

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int mtmd_tokenize(IntPtr ctx, IntPtr output_chunks, ref mtmd_input_text text, IntPtr[] bitmaps, UIntPtr n_bitmaps);

        [DllImport("mtmd.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int mtmd_helper_eval_chunks(IntPtr ctx, IntPtr lctx, IntPtr chunks, int n_past, int seq_id, int n_batch, byte logits_last, out int new_n_past);

        public static byte[] Utf8Z(string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s ?? "");
            byte[] z = new byte[b.Length + 1];
            Array.Copy(b, z, b.Length);
            return z;
        }
    }

    public class NativeLlamaRunner
    {
        private static bool _backendInited = false;
        private static readonly object _initLock = new object();
        private static readonly object _logLock = new object();
        private static readonly List<string> _logLines = new List<string>();
        private static LlamaInterop.llama_log_callback _pinnedLogCb;

        public static void AppendLog(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string ts = DateTime.Now.ToString("HH:mm:ss");
            string clean = line.Replace("\r", "").TrimEnd('\n');
            lock (_logLock)
            {
                foreach (string part in clean.Split('\n'))
                {
                    string s = part.Trim();
                    if (string.IsNullOrEmpty(s)) continue;
                    _logLines.Add(ts + " " + s);
                    if (_logLines.Count > 140) _logLines.RemoveAt(0);
                }
            }
        }

        public static List<string> GetRecentLogs(int maxLines)
        {
            lock (_logLock)
            {
                int count = Math.Min(maxLines, _logLines.Count);
                if (count <= 0) return new List<string>();
                return _logLines.GetRange(_logLines.Count - count, count);
            }
        }

        private readonly object _runLock = new object();
        private IntPtr _model = IntPtr.Zero;
        private IntPtr _ctx = IntPtr.Zero;
        private IntPtr _vocab = IntPtr.Zero;
        private IntPtr _mtmd = IntPtr.Zero;
        private readonly List<IntPtr> _pinnedAlloc = new List<IntPtr>();

        private readonly List<int> _kvTokens = new List<int>();
        private const int MaxPromptCheckpointBytes = 128 * 1024 * 1024;
        private bool _canCheckpointPrompt;
        private byte[] _promptCheckpoint;
        private UIntPtr _promptCheckpointSize;
        private int[] _promptCheckpointTokens;
        private int _nPast = 0;
        private bool _kvHasMedia = false;
        private int _kvMediaStartPos = -1;
        private LlamaInterop.ggml_abort_callback _abortCb;
        private volatile bool _abortFlag = false;

        public string ActiveModelPath { get; private set; }
        public string ActiveMmprojPath { get; private set; }
        public string PerfMode { get; private set; }
        public bool IsLoaded { get { return _model != IntPtr.Zero && _ctx != IntPtr.Zero; } }
        public bool IsLoading { get; private set; }
        public bool VisionReady { get { return _mtmd != IntPtr.Zero && LlamaInterop.mtmd_support_vision(_mtmd); } }
        public uint ContextSize { get { return _ctx != IntPtr.Zero ? LlamaInterop.llama_n_ctx(_ctx) : 32768u; } }
        public string LastError { get; private set; }
        public Action<string> OnPhase;

        public NativeLlamaRunner()
        {
            ActiveModelPath = "";
            ActiveMmprojPath = "";
            PerfMode = "fast";
            LastError = "";
        }

        private static void EnsureBackendInitialized(string dllDir)
        {
            lock (_initLock)
            {
                if (_backendInited) return;
                if (!Directory.Exists(dllDir))
                    throw new DirectoryNotFoundException("Папка движка не найдена: " + dllDir);

                LlamaInterop.SetDllDirectory(dllDir);
                LlamaInterop.ggml_backend_load_all_from_path(LlamaInterop.Utf8Z(dllDir));

                _pinnedLogCb = delegate(int level, IntPtr textPtr, IntPtr userData)
                {
                    try
                    {
                        string msg = Marshal.PtrToStringAnsi(textPtr) ?? "";
                        if (string.IsNullOrWhiteSpace(msg)) return;
                        if (level >= 4 || msg.Contains("CUDA") || msg.Contains("offload") || msg.Contains("ctx") || msg.Contains("error"))
                            AppendLog(msg);
                        if (level >= 4) // warn/error
                            File.AppendAllText(Path.Combine(Paths.BaseDir, "llama_native.log"), msg);
                    }
                    catch { }
                };
                LlamaInterop.llama_log_set(_pinnedLogCb, IntPtr.Zero);
                LlamaInterop.mtmd_log_set(_pinnedLogCb, IntPtr.Zero);
                LlamaInterop.llama_backend_init();
                _backendInited = true;
            }
        }

        public string LoadModel(string modelPath, string perfMode, bool useVision)
        {
            lock (_runLock)
            {
                IsLoading = true;
                LastError = "";
                try
                {
                    UnloadInternal();

                    string dllDir = Paths.FindLlamaDir();
                    if (string.IsNullOrEmpty(dllDir) || !File.Exists(Path.Combine(dllDir, "llama.dll")))
                    {
                        LastError = "Не найдена llama.dll в " + dllDir + ". Запустите setup.bat.";
                        return LastError;
                    }
                    if (!File.Exists(modelPath))
                    {
                        LastError = "Файл модели не найден: " + modelPath;
                        return LastError;
                    }

                    EnsureBackendInitialized(dllDir);

                    var cfg = Paths.CurrentConfig ?? new AppConfig();
                    var mp = LlamaInterop.llama_model_default_params();
                    IntPtr cpuBuft = LlamaInterop.ggml_backend_cpu_buffer_type();

                    bool isCpu = string.Equals(perfMode, "cpu", StringComparison.OrdinalIgnoreCase);
                    bool isBlender = string.Equals(perfMode, "blender", StringComparison.OrdinalIgnoreCase);

                    if (cfg.gpuLayers >= 0)
                    {
                        mp.n_gpu_layers = cfg.gpuLayers;
                    }
                    else if (isCpu)
                    {
                        mp.n_gpu_layers = 0;
                    }
                    else if (isBlender)
                    {
                        mp.n_gpu_layers = 22;
                    }
                    else
                    {
                        mp.n_gpu_layers = 999;
                    }

                    if (mp.n_gpu_layers > 0)
                    {
                        if (cfg.moeGpuBlocks >= 0)
                        {
                            if (cfg.moeGpuBlocks == 0)
                            {
                                mp.tensor_buft_overrides = BuildOverrides(new string[] { @"\.ffn_.*exps" }, cpuBuft);
                            }
                            else if (cfg.moeGpuBlocks < 64)
                            {
                                var patList = new List<string>();
                                for (int bi = cfg.moeGpuBlocks; bi < 64; bi++)
                                    patList.Add(string.Format(@"blk\.{0}\.ffn_.*exps", bi));
                                mp.tensor_buft_overrides = BuildOverrides(patList.ToArray(), cpuBuft);
                            }
                        }
                        else if (isBlender)
                        {
                            mp.tensor_buft_overrides = BuildOverrides(new string[] { @"\.ffn_.*exps" }, cpuBuft);
                        }
                        else
                        {
                            // Auto-fit VRAM based on model file size and currently free GPU memory
                            long modelMiB = new FileInfo(modelPath).Length / (1024L * 1024L);
                            long freeMiB = QueryFreeVramMiB();
                            long reserveMiB = cfg.vramReserveMb > 0 ? cfg.vramReserveMb : 1400;

                            if (freeMiB > 0 && modelMiB + reserveMiB <= freeMiB)
                            {
                                // Entire model fits comfortably in VRAM -> 100% GPU speed
                            }
                            else
                            {
                                int gpuMoEBlocks = 4;
                                if (freeMiB > 4500 && modelMiB > 0)
                                {
                                    long extraMiB = freeMiB - (2800 + reserveMiB);
                                    if (extraMiB < 0) extraMiB = 0;
                                    double approxPerBlockMiB = Math.Max(150.0, (modelMiB * 0.85) / 40.0);
                                    gpuMoEBlocks = Math.Max(0, Math.Min(12, (int)(extraMiB / approxPerBlockMiB)));
                                }
                                else if (freeMiB > 0 && freeMiB < 3800)
                                {
                                    gpuMoEBlocks = 0;
                                }

                                if (gpuMoEBlocks == 0)
                                {
                                    mp.tensor_buft_overrides = BuildOverrides(new string[] { @"\.ffn_.*exps" }, cpuBuft);
                                }
                                else
                                {
                                    var patList = new List<string>();
                                    for (int bi = gpuMoEBlocks; bi < 64; bi++)
                                        patList.Add(string.Format(@"blk\.{0}\.ffn_.*exps", bi));
                                    mp.tensor_buft_overrides = BuildOverrides(patList.ToArray(), cpuBuft);
                                }
                            }
                        }
                    }

                    _model = LlamaInterop.llama_model_load_from_file(LlamaInterop.Utf8Z(modelPath), mp);
                    if (_model == IntPtr.Zero)
                    {
                        LastError = "Не удалось загрузить модель: " + modelPath;
                        UnloadInternal();
                        return LastError;
                    }

                    _vocab = LlamaInterop.llama_model_get_vocab(_model);
                    _canCheckpointPrompt = LlamaInterop.llama_model_is_hybrid(_model) ||
                        LlamaInterop.llama_model_is_recurrent(_model);

                    var cp = LlamaInterop.llama_context_default_params();
                    bool isFast16k = string.Equals(perfMode, "fast16k", StringComparison.OrdinalIgnoreCase);
                    uint defCtx = (uint)((isBlender || isCpu || isFast16k) ? 16384 : 32768);
                    uint defBatch = (uint)((isBlender || isCpu || isFast16k) ? 512 : 1024);
                    uint defUbatch = (uint)((isFast16k || isBlender) ? 128 : 256);
                    int defThreads = Math.Min(Environment.ProcessorCount, isBlender ? 4 : 6);
                    int defThreadsBatch = Math.Min(Environment.ProcessorCount, isBlender ? 6 : 10);

                    cp.n_ctx = cfg.contextSize >= 512 ? (uint)cfg.contextSize : defCtx;
                    cp.n_batch = cfg.nBatch >= 32 ? (uint)cfg.nBatch : defBatch;
                    cp.n_ubatch = cfg.nUbatch >= 32 ? (uint)cfg.nUbatch : defUbatch;
                    if (cp.n_ubatch > cp.n_batch) cp.n_ubatch = cp.n_batch;
                    cp.n_threads = cfg.threadsGen > 0 ? cfg.threadsGen : defThreads;
                    cp.n_threads_batch = cfg.threadsBatch > 0 ? cfg.threadsBatch : defThreadsBatch;
                    cp.flash_attn_type = cfg.flashAttn ? 1 : 0;

                    int kvType = 8; // Q8_0
                    if (string.Equals(cfg.kvCacheType, "f16", StringComparison.OrdinalIgnoreCase)) kvType = 1;
                    else if (string.Equals(cfg.kvCacheType, "q4_0", StringComparison.OrdinalIgnoreCase)) kvType = 2;
                    else if (isCpu && string.IsNullOrEmpty(cfg.kvCacheType)) kvType = 1;
                    cp.type_k = kvType;
                    cp.type_v = kvType;

                    if (string.Equals(cfg.offloadKqv, "on", StringComparison.OrdinalIgnoreCase)) cp.offload_kqv = 1;
                    else if (string.Equals(cfg.offloadKqv, "off", StringComparison.OrdinalIgnoreCase)) cp.offload_kqv = 0;
                    else cp.offload_kqv = (byte)(isCpu ? 0 : 1);

                    cp.n_seq_max = 1;
                    cp.no_perf = 1;
                    cp.op_offload = 1;
                    cp.kv_unified = 1;

                    _ctx = LlamaInterop.llama_init_from_model(_model, cp);
                    if (_ctx == IntPtr.Zero)
                    {
                        LastError = "Не удалось создать llama_context (возможно нехватка VRAM/RAM).";
                        AppendLog("[error] " + LastError);
                        UnloadInternal();
                        return LastError;
                    }
                    AppendLog(string.Format("[init] loaded {0} (ctx={1}, gpu_layers={2}, kv={3})",
                        Path.GetFileName(modelPath), cp.n_ctx, mp.n_gpu_layers, cfg.kvCacheType ?? "q8_0"));

                    _abortCb = delegate(IntPtr ud) { return _abortFlag ? (byte)1 : (byte)0; };
                    LlamaInterop.llama_set_abort_callback(_ctx, _abortCb, IntPtr.Zero);

                    string mmPath = useVision ? Paths.FindMmprojForModel(modelPath) : "";
                    if (!string.IsNullOrEmpty(mmPath) && File.Exists(mmPath))
                    {
                        var vp = LlamaInterop.mtmd_context_params_default();
                        vp.use_gpu = 0; // keep RTX 4060 VRAM free for LLM / Blender
                        vp.n_threads = cfg.threadsBatch > 0 ? cfg.threadsBatch : 10;
                        vp.warmup = 0;
                        _mtmd = LlamaInterop.mtmd_init_from_file(LlamaInterop.Utf8Z(mmPath), _model, vp);
                        ActiveMmprojPath = _mtmd != IntPtr.Zero ? mmPath : "";
                    }
                    else
                    {
                        ActiveMmprojPath = "";
                    }

                    ActiveModelPath = modelPath;
                    PerfMode = string.IsNullOrEmpty(perfMode) ? "fast" : perfMode;
                    Paths.CurrentConfig.lastModelPath = modelPath;
                    Paths.CurrentConfig.perfMode = PerfMode;
                    Paths.CurrentConfig.visionEnabled = useVision;
                    Paths.SaveConfig();
                    return "";
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    UnloadInternal();
                    return LastError;
                }
                finally
                {
                    IsLoading = false;
                }
            }
        }

        public void ResetMemory()
        {
            lock (_runLock)
            {
                if (_ctx != IntPtr.Zero)
                {
                    try
                    {
                        IntPtr mem = LlamaInterop.llama_get_memory(_ctx);
                        if (mem != IntPtr.Zero) LlamaInterop.llama_memory_clear(mem, 1);
                    }
                    catch { }
                }
                _kvTokens.Clear();
                _nPast = 0;
                _kvHasMedia = false;
                _kvMediaStartPos = -1;
                ClearPromptCheckpoint();
            }
        }

        private void ClearPromptCheckpoint()
        {
            _promptCheckpoint = null;
            _promptCheckpointSize = UIntPtr.Zero;
            _promptCheckpointTokens = null;
        }

        private void SavePromptCheckpoint(int[] promptTokens, int length)
        {
            UIntPtr size = LlamaInterop.llama_state_seq_get_size(_ctx, 0);
            ulong bytes = size.ToUInt64();
            if (bytes == 0 || bytes > MaxPromptCheckpointBytes) return;

            if (_promptCheckpoint == null || _promptCheckpoint.Length < (int)bytes)
            {
                try
                {
                    _promptCheckpoint = new byte[(int)bytes];
                }
                catch (OutOfMemoryException)
                {
                    ClearPromptCheckpoint();
                    return;
                }
            }

            _promptCheckpointSize = LlamaInterop.llama_state_seq_get_data(_ctx, _promptCheckpoint, size, 0);
            if (!_promptCheckpointSize.Equals(size))
            {
                ClearPromptCheckpoint();
                return;
            }

            _promptCheckpointTokens = new int[length];
            Array.Copy(promptTokens, _promptCheckpointTokens, length);
            AppendLog(string.Format("[prompt] checkpoint={0} tokens, {1:F1} MiB",
                length, bytes / (1024.0 * 1024.0)));
        }

        private int RestorePromptCheckpoint(IntPtr memory, int[] promptTokens, int sharedLength)
        {
            if (_promptCheckpointTokens == null || _promptCheckpointTokens.Length > sharedLength)
                return 0;
            for (int i = 0; i < _promptCheckpointTokens.Length; i++)
                if (_promptCheckpointTokens[i] != promptTokens[i]) return 0;

            LlamaInterop.llama_memory_clear(memory, 0);
            if (!LlamaInterop.llama_state_seq_set_data(_ctx, _promptCheckpoint, _promptCheckpointSize, 0).Equals(_promptCheckpointSize))
            {
                ClearPromptCheckpoint();
                return 0;
            }

            _kvTokens.Clear();
            _kvTokens.AddRange(_promptCheckpointTokens);
            AppendLog(string.Format("[prompt] checkpoint restored={0} tokens", _kvTokens.Count));
            return _kvTokens.Count;
        }

        private static long QueryFreeVramMiB()
        {
            const int discreteGpu = 1; // GGML_BACKEND_DEVICE_TYPE_GPU
            ulong freeBytes = 0;
            ulong deviceCount = LlamaInterop.ggml_backend_dev_count().ToUInt64();
            for (ulong i = 0; i < deviceCount; i++)
            {
                IntPtr device = LlamaInterop.ggml_backend_dev_get(new UIntPtr(i));
                if (LlamaInterop.ggml_backend_dev_type(device) != discreteGpu) continue;
                UIntPtr free, total;
                LlamaInterop.ggml_backend_dev_memory(device, out free, out total);
                freeBytes = Math.Max(freeBytes, free.ToUInt64());
            }
            return (long)(freeBytes / (1024UL * 1024UL));
        }

        private IntPtr BuildOverrides(string[] regexPatterns, IntPtr buft)
        {
            int count = regexPatterns.Length;
            int structSize = Marshal.SizeOf(typeof(LlamaInterop.llama_model_tensor_buft_override));
            IntPtr arr = Marshal.AllocHGlobal(structSize * (count + 1));
            _pinnedAlloc.Add(arr);

            for (int i = 0; i <= count; i++)
            {
                var ov = new LlamaInterop.llama_model_tensor_buft_override();
                if (i < count)
                {
                    byte[] z = LlamaInterop.Utf8Z(regexPatterns[i]);
                    IntPtr pStr = Marshal.AllocHGlobal(z.Length);
                    Marshal.Copy(z, 0, pStr, z.Length);
                    _pinnedAlloc.Add(pStr);
                    ov.pattern = pStr;
                    ov.buft = buft;
                }
                else
                {
                    ov.pattern = IntPtr.Zero;
                    ov.buft = IntPtr.Zero;
                }
                Marshal.StructureToPtr(ov, IntPtr.Add(arr, i * structSize), false);
            }
            return arr;
        }

        public void Unload()
        {
            lock (_runLock)
            {
                UnloadInternal();
            }
        }

        private void UnloadInternal()
        {
            _kvTokens.Clear();
            _nPast = 0;
            _kvHasMedia = false;
            _canCheckpointPrompt = false;
            ClearPromptCheckpoint();

            if (_mtmd != IntPtr.Zero) { try { LlamaInterop.mtmd_free(_mtmd); } catch { } _mtmd = IntPtr.Zero; }
            if (_ctx != IntPtr.Zero) { try { LlamaInterop.llama_free(_ctx); } catch { } _ctx = IntPtr.Zero; }
            if (_model != IntPtr.Zero) { try { LlamaInterop.llama_model_free(_model); } catch { } _model = IntPtr.Zero; }
            _vocab = IntPtr.Zero;

            foreach (IntPtr ptr in _pinnedAlloc)
            {
                try { Marshal.FreeHGlobal(ptr); } catch { }
            }
            _pinnedAlloc.Clear();
        }

        public void Generate(
            string promptText,
            List<byte[]> imagesBytes,
            float temperature,
            int maxGenTokens,
            Action<string, int, double> onTokenText,
            CancellationToken ct,
            out int outPromptTokens,
            out double outPromptMs,
            out int outGenTokens,
            out double outGenMs,
            out bool outAborted,
            out string outError)
        {
            outPromptTokens = 0;
            outPromptMs = 0;
            outGenTokens = 0;
            outGenMs = 0;
            outAborted = false;
            outError = "";

            lock (_runLock)
            {
                if (!IsLoaded)
                {
                    outError = "Модель ещё не загружена.";
                    return;
                }

                int nBatch = (int)LlamaInterop.llama_n_batch(_ctx);
                int maxCtx = (int)LlamaInterop.llama_n_ctx(_ctx);
                IntPtr mem = LlamaInterop.llama_get_memory(_ctx);
                var scfg = Paths.CurrentConfig ?? new AppConfig();
                _abortFlag = false;
                var ctReg = ct.Register(delegate { _abortFlag = true; });
                IntPtr smpl = IntPtr.Zero;
                var singleBatch = default(LlamaInterop.llama_batch);
                bool hasSingleBatch = false;

                try
                {
                    var swPrompt = System.Diagnostics.Stopwatch.StartNew();
                    bool useMedia = imagesBytes != null && imagesBytes.Count > 0 && _mtmd != IntPtr.Zero;

                    if (_kvHasMedia)
                    {
                        if (_kvMediaStartPos >= 0 && LlamaInterop.llama_memory_seq_rm(mem, 0, _kvMediaStartPos, -1))
                        {
                            _nPast = _kvMediaStartPos;
                            if (_kvTokens.Count > _kvMediaStartPos)
                                _kvTokens.RemoveRange(_kvMediaStartPos, _kvTokens.Count - _kvMediaStartPos);
                        }
                        else
                        {
                            LlamaInterop.llama_memory_clear(mem, 1);
                            _kvTokens.Clear();
                            _nPast = 0;
                        }
                        _kvHasMedia = false;
                        _kvMediaStartPos = -1;
                    }

                    if (useMedia)
                    {
                        int mediaIdx = promptText.IndexOf("<__media__>", StringComparison.Ordinal);
                        string evalPrompt = promptText;
                        if (mediaIdx > 0)
                        {
                            string prefixText = promptText.Substring(0, mediaIdx);
                            evalPrompt = promptText.Substring(mediaIdx);
                            int[] prefixTokens = Tokenize(prefixText, false, true);
                            if (prefixTokens.Length >= maxCtx - 512)
                            {
                                outError = string.Format("Контекст переполнен ({0} / {1} ток).", prefixTokens.Length, maxCtx);
                                return;
                            }
                            int lcp = 0;
                            int minLen = Math.Min(_kvTokens.Count, prefixTokens.Length);
                            while (lcp < minLen && _kvTokens[lcp] == prefixTokens[lcp]) lcp++;
                            if (lcp < _kvTokens.Count)
                            {
                                if (lcp == 0 || !LlamaInterop.llama_memory_seq_rm(mem, 0, lcp, -1))
                                {
                                    LlamaInterop.llama_memory_clear(mem, 1);
                                    _kvTokens.Clear();
                                    lcp = 0;
                                }
                                else
                                {
                                    _kvTokens.RemoveRange(lcp, _kvTokens.Count - lcp);
                                }
                            }
                            int toEvalPre = prefixTokens.Length - lcp;
                            AppendLog(string.Format("[prompt] vision kv_reuse={0}/{1}, eval_pre={2}", lcp, prefixTokens.Length, toEvalPre));
                            if (OnPhase != null) OnPhase(string.Format("Кодирую скриншот и читаю промпт (кэш {0}, новых {1} ток)...", lcp, toEvalPre));
                            for (int offset = 0; offset < toEvalPre; offset += nBatch)
                            {
                                if (ct.IsCancellationRequested) { outAborted = true; return; }
                                int chunk = Math.Min(nBatch, toEvalPre - offset);
                                int rc = DecodeTokensChunk(prefixTokens, lcp + offset, chunk, lcp + offset, false);
                                if (rc != 0)
                                {
                                    ResetMemory();
                                    if (ct.IsCancellationRequested) { outAborted = true; return; }
                                    outError = "Ошибка llama_decode на префиксе Vision (код " + rc + ")";
                                    return;
                                }
                                for (int j = 0; j < chunk; j++) _kvTokens.Add(prefixTokens[lcp + offset + j]);
                            }
                            _nPast = _kvTokens.Count;
                            _kvMediaStartPos = _nPast;
                            _kvHasMedia = true;
                        }
                        else
                        {
                            LlamaInterop.llama_memory_clear(mem, 1);
                            _kvTokens.Clear();
                            _nPast = 0;
                            _kvMediaStartPos = 0;
                            _kvHasMedia = true;
                        }

                        var bitmaps = new List<IntPtr>();
                        var rgbAllocs = new List<IntPtr>();
                        IntPtr textPtr = IntPtr.Zero;
                        IntPtr chunks = IntPtr.Zero;
                        try
                        {
                            foreach (byte[] rawImg in imagesBytes)
                            {
                                uint w, h;
                                IntPtr rgbPtr = DecodeImageToRgb24(rawImg, out w, out h);
                                if (rgbPtr == IntPtr.Zero) continue;
                                rgbAllocs.Add(rgbPtr);
                                IntPtr bm = LlamaInterop.mtmd_bitmap_init(w, h, rgbPtr);
                                if (bm != IntPtr.Zero) bitmaps.Add(bm);
                            }

                            byte[] utf8Prompt = LlamaInterop.Utf8Z(evalPrompt);
                            textPtr = Marshal.AllocHGlobal(utf8Prompt.Length);
                            Marshal.Copy(utf8Prompt, 0, textPtr, utf8Prompt.Length);

                            var inpText = new LlamaInterop.mtmd_input_text
                            {
                                text = textPtr,
                                text_len = (UIntPtr)(utf8Prompt.Length - 1),
                                add_special = 0,
                                parse_special = 1
                            };

                            chunks = LlamaInterop.mtmd_input_chunks_init();
                            int tokRes = LlamaInterop.mtmd_tokenize(_mtmd, chunks, ref inpText, bitmaps.ToArray(), (UIntPtr)bitmaps.Count);
                            if (tokRes != 0)
                            {
                                outError = "Ошибка mtmd_tokenize (код " + tokRes + ")";
                                return;
                            }

                            int newNPast;
                            int evalRes = LlamaInterop.mtmd_helper_eval_chunks(_mtmd, _ctx, chunks, _nPast, 0, nBatch, 1, out newNPast);
                            if (evalRes != 0)
                            {
                                ResetMemory();
                                outError = ct.IsCancellationRequested ? "" : ("Ошибка mtmd_helper_eval_chunks (код " + evalRes + ")");
                                outAborted = ct.IsCancellationRequested;
                                return;
                            }
                            _nPast = newNPast;
                            outPromptTokens = newNPast;
                        }
                        finally
                        {
                            if (chunks != IntPtr.Zero) LlamaInterop.mtmd_input_chunks_free(chunks);
                            if (textPtr != IntPtr.Zero) Marshal.FreeHGlobal(textPtr);
                            foreach (IntPtr bm in bitmaps) LlamaInterop.mtmd_bitmap_free(bm);
                            foreach (IntPtr rp in rgbAllocs) Marshal.FreeHGlobal(rp);
                        }
                    }
                    else
                    {

                        int[] promptTokens = Tokenize(promptText, false, true);
                        if (promptTokens.Length >= maxCtx - 64)
                        {
                            outError = string.Format("Контекст переполнен ({0} / {1} ток).", promptTokens.Length, maxCtx);
                            return;
                        }

                        int lcp = 0;
                        int minLen = Math.Min(_kvTokens.Count, promptTokens.Length);
                        while (lcp < minLen && _kvTokens[lcp] == promptTokens[lcp]) lcp++;
                        if (lcp == promptTokens.Length && lcp > 0) lcp--;

                        if (lcp < _kvTokens.Count)
                        {
                            bool rmOk = (lcp > 0) && LlamaInterop.llama_memory_seq_rm(mem, 0, lcp, -1);
                            AppendLog(string.Format("[prompt] lcp={0}/{1} seq_rm={2}", lcp, _kvTokens.Count, rmOk));
                            if (!rmOk)
                            {
                                lcp = RestorePromptCheckpoint(mem, promptTokens, lcp);
                                if (lcp == 0)
                                {
                                    LlamaInterop.llama_memory_clear(mem, 1);
                                    _kvTokens.Clear();
                                }
                            }
                            else
                            {
                                _kvTokens.RemoveRange(lcp, _kvTokens.Count - lcp);
                            }
                        }

                        int toEval = promptTokens.Length - lcp;
                        int checkpointLength = _promptCheckpointTokens == null ? 0 : _promptCheckpointTokens.Length;
                        // Keep a few tokens before the generation boundary to allow for retokenization of the last turn.
                        int checkpointAt = _canCheckpointPrompt && promptTokens.Length >= 256 &&
                            (checkpointLength == 0 || checkpointLength > lcp || promptTokens.Length - checkpointLength >= 128)
                            ? Math.Max(lcp + 1, promptTokens.Length - 8) : 0;
                        outPromptTokens = promptTokens.Length;
                        AppendLog(string.Format("[prompt] kv_reuse={0}/{1}, eval_new={2}", lcp, promptTokens.Length, toEval));
                        if (OnPhase != null) OnPhase(string.Format("Читаю промпт (кэш {0}, новых {1} ток)...", lcp, toEval));
                        for (int offset = lcp; offset < promptTokens.Length;)
                        {
                            if (ct.IsCancellationRequested) { outAborted = true; return; }
                            int chunk = Math.Min(nBatch, promptTokens.Length - offset);
                            if (checkpointAt > offset) chunk = Math.Min(chunk, checkpointAt - offset);
                            int rc = DecodeTokensChunk(promptTokens, offset, chunk, offset, offset + chunk == promptTokens.Length);
                            if (rc != 0)
                            {
                                ResetMemory();
                                if (ct.IsCancellationRequested) { outAborted = true; return; }
                                outError = "Ошибка llama_decode при обработке промпта (код " + rc + ")";
                                return;
                            }
                            for (int j = 0; j < chunk; j++) _kvTokens.Add(promptTokens[offset + j]);
                            offset += chunk;
                            if (offset == checkpointAt && !ct.IsCancellationRequested)
                                SavePromptCheckpoint(promptTokens, offset);
                        }
                        _nPast = _kvTokens.Count;
                    }

                    swPrompt.Stop();
                    outPromptMs = Math.Max(1.0, swPrompt.Elapsed.TotalMilliseconds);
                    AppendLog(string.Format("[prompt] eval done in {0:0} ms ({1:0.0} tok/s)",
                        outPromptMs, outPromptTokens / Math.Max(0.001, outPromptMs / 1000.0)));

                    // Sampler chain (Qwen4 recommended order: top_k -> top_p -> min_p -> penalties -> temp -> dist)
                    var sp = LlamaInterop.llama_sampler_chain_default_params();
                    smpl = LlamaInterop.llama_sampler_chain_init(sp);
                    int nVocab = LlamaInterop.llama_vocab_n_tokens(_vocab);
                    int topK = scfg.topK > 0 ? scfg.topK : 20;
                    float topP = (float)(scfg.topP > 0 && scfg.topP <= 1.0 ? scfg.topP : 0.95);
                    float minP = (float)(scfg.minP >= 0 && scfg.minP <= 1.0 ? scfg.minP : 0.05);
                    float repPen = (float)(scfg.repeatPenalty >= 0.8 && scfg.repeatPenalty <= 2.5 ? scfg.repeatPenalty : 1.03);
                    int repLastN = scfg.repeatLastN >= 0 ? scfg.repeatLastN : 64;
                    uint seedVal = scfg.seed >= 0 ? (uint)scfg.seed : (uint)(Environment.TickCount & 0x7FFFFFFF);

                    LlamaInterop.llama_sampler_chain_add(smpl, LlamaInterop.llama_sampler_init_top_k(topK));
                    LlamaInterop.llama_sampler_chain_add(smpl, LlamaInterop.llama_sampler_init_top_p(topP, (UIntPtr)1));
                    LlamaInterop.llama_sampler_chain_add(smpl, LlamaInterop.llama_sampler_init_min_p(minP, (UIntPtr)1));
                    LlamaInterop.llama_sampler_chain_add(smpl, LlamaInterop.llama_sampler_init_penalties(nVocab, repLastN, repPen, 0f, 0f));
                    LlamaInterop.llama_sampler_chain_add(smpl, LlamaInterop.llama_sampler_init_temp(temperature));
                    LlamaInterop.llama_sampler_chain_add(smpl, LlamaInterop.llama_sampler_init_dist(seedVal));

                    var swGen = System.Diagnostics.Stopwatch.StartNew();
                    var utf8Decoder = Encoding.UTF8.GetDecoder();
                    byte[] pieceBuf = new byte[256];
                    char[] charBuf = new char[512];
                    singleBatch = LlamaInterop.llama_batch_init(1, 0, 1);
                    hasSingleBatch = true;
                    singleBatch.n_tokens = 1;
                    IntPtr singleSeqRow = Marshal.ReadIntPtr(singleBatch.seq_id, 0);
                    Marshal.WriteInt32(singleBatch.n_seq_id, 1);
                    Marshal.WriteInt32(singleSeqRow, 0);
                    Marshal.WriteByte(singleBatch.logits, 1);

                    for (int i = 0; i < maxGenTokens; i++)
                    {
                        if (ct.IsCancellationRequested) { outAborted = true; break; }
                        if (_nPast >= maxCtx - 2) break;

                        int tok = LlamaInterop.llama_sampler_sample(smpl, _ctx, -1);
                        if (LlamaInterop.llama_vocab_is_eog(_vocab, tok)) break;

                        int plen = LlamaInterop.llama_token_to_piece(_vocab, tok, pieceBuf, pieceBuf.Length, 0, 1);
                        if (plen < 0)
                        {
                            pieceBuf = new byte[-plen + 4];
                            plen = LlamaInterop.llama_token_to_piece(_vocab, tok, pieceBuf, pieceBuf.Length, 0, 1);
                        }
                        string pieceText = "";
                        if (plen > 0)
                        {
                            int charsDecoded = utf8Decoder.GetChars(pieceBuf, 0, plen, charBuf, 0, false);
                            if (charsDecoded > 0) pieceText = new string(charBuf, 0, charsDecoded);
                        }

                        if (pieceText.Contains("<|im_end|>") || pieceText.Contains("<|endoftext|>"))
                            break;

                        outGenTokens++;
                        outGenMs = Math.Max(1.0, swGen.Elapsed.TotalMilliseconds);
                        if (!string.IsNullOrEmpty(pieceText) && onTokenText != null)
                        {
                            onTokenText(pieceText, outGenTokens, outGenMs);
                        }

                        if (ct.IsCancellationRequested) { outAborted = true; break; }

                        Marshal.WriteInt32(singleBatch.token, tok);
                        Marshal.WriteInt32(singleBatch.pos, _nPast);
                        int drc = LlamaInterop.llama_decode(_ctx, singleBatch);
                        if (drc != 0)
                        {
                            ResetMemory();
                            if (ct.IsCancellationRequested) outAborted = true;
                            else outError = "Ошибка llama_decode на генерации (код " + drc + ")";
                            break;
                        }
                        if (!_kvHasMedia) _kvTokens.Add(tok);
                        _nPast++;
                    }
                    swGen.Stop();
                    outGenMs = Math.Max(1.0, swGen.Elapsed.TotalMilliseconds);
                    AppendLog(string.Format("[gen] {0} tok in {1:0.0}s ({2:0.1} tok/s)",
                        outGenTokens, outGenMs / 1000.0, outGenTokens / Math.Max(0.001, outGenMs / 1000.0)));
                }
                finally
                {
                    ctReg.Dispose();
                    if (hasSingleBatch) LlamaInterop.llama_batch_free(singleBatch);
                    if (smpl != IntPtr.Zero) LlamaInterop.llama_sampler_free(smpl);
                }
            }
        }

        private int[] Tokenize(string text, bool addSpecial, bool parseSpecial)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(text ?? "");
            IntPtr textPtr = Marshal.AllocHGlobal(Math.Max(1, utf8.Length));
            try
            {
                if (utf8.Length > 0) Marshal.Copy(utf8, 0, textPtr, utf8.Length);
                int maxTok = utf8.Length + 64;
                int[] buf = new int[maxTok];
                int n = LlamaInterop.llama_tokenize(_vocab, textPtr, utf8.Length, buf, maxTok, addSpecial ? (byte)1 : (byte)0, parseSpecial ? (byte)1 : (byte)0);
                if (n < 0)
                {
                    maxTok = -n + 16;
                    buf = new int[maxTok];
                    n = LlamaInterop.llama_tokenize(_vocab, textPtr, utf8.Length, buf, maxTok, addSpecial ? (byte)1 : (byte)0, parseSpecial ? (byte)1 : (byte)0);
                }
                int count = Math.Max(0, n);
                int[] res = new int[count];
                Array.Copy(buf, res, count);
                return res;
            }
            finally
            {
                Marshal.FreeHGlobal(textPtr);
            }
        }

        private int DecodeTokensChunk(int[] tokens, int offset, int count, int startPos, bool logitsLast)
        {
            var batch = LlamaInterop.llama_batch_init(count, 0, 1);
            try
            {
                batch.n_tokens = count;
                int[] slice = new int[count];
                int[] poses = new int[count];
                int[] nseqs = new int[count];
                byte[] logits = new byte[count];
                for (int i = 0; i < count; i++)
                {
                    slice[i] = tokens[offset + i];
                    poses[i] = startPos + i;
                    nseqs[i] = 1;
                    logits[i] = (logitsLast && i == count - 1) ? (byte)1 : (byte)0;
                    IntPtr seqRowPtr = Marshal.ReadIntPtr(batch.seq_id, i * IntPtr.Size);
                    Marshal.WriteInt32(seqRowPtr, 0);
                }
                Marshal.Copy(slice, 0, batch.token, count);
                Marshal.Copy(poses, 0, batch.pos, count);
                Marshal.Copy(nseqs, 0, batch.n_seq_id, count);
                Marshal.Copy(logits, 0, batch.logits, count);
                return LlamaInterop.llama_decode(_ctx, batch);
            }
            finally
            {
                LlamaInterop.llama_batch_free(batch);
            }
        }

        private static IntPtr DecodeImageToRgb24(byte[] encodedBytes, out uint width, out uint height)
        {
            width = 0;
            height = 0;
            try
            {
                using (var ms = new MemoryStream(encodedBytes))
                using (var rawBmp = new Bitmap(ms))
                {
                    width = (uint)rawBmp.Width;
                    height = (uint)rawBmp.Height;
                    int w = rawBmp.Width, h = rawBmp.Height;
                    var rect = new Rectangle(0, 0, w, h);
                    using (var rgbBmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(rgbBmp))
                            g.DrawImage(rawBmp, 0, 0, w, h);
                        var bd = rgbBmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                        try
                        {
                            int rowBytes = w * 3;
                            byte[] outRgb = new byte[rowBytes * h];
                            byte[] rowTmp = new byte[Math.Abs(bd.Stride)];
                            for (int y = 0; y < h; y++)
                            {
                                Marshal.Copy(IntPtr.Add(bd.Scan0, y * bd.Stride), rowTmp, 0, rowBytes);
                                // GDI+ 24bpp is BGR -> swap to RGB for mtmd_bitmap_init
                                int dstBase = y * rowBytes;
                                for (int x = 0; x < rowBytes; x += 3)
                                {
                                    outRgb[dstBase + x] = rowTmp[x + 2];
                                    outRgb[dstBase + x + 1] = rowTmp[x + 1];
                                    outRgb[dstBase + x + 2] = rowTmp[x];
                                }
                            }
                            IntPtr ptr = Marshal.AllocHGlobal(outRgb.Length);
                            Marshal.Copy(outRgb, 0, ptr, outRgb.Length);
                            return ptr;
                        }
                        finally
                        {
                            rgbBmp.UnlockBits(bd);
                        }
                    }
                }
            }
            catch { return IntPtr.Zero; }
        }
    }
}
