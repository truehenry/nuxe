param(
    [Parameter(Mandatory = $true)][string]$Dll,
    [Parameter(Mandatory = $true)][string]$AssetsDirectory,
    [Parameter(Mandatory = $true)][string]$Output
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# JsParseScript compiles without executing X's JavaScript. This is the classic-script
# grammar in ChakraCore 1.3, not the WebView's module loader or its DOM.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class ChakraProbe {
    [DllImport("ChakraCore.dll", CallingConvention = CallingConvention.StdCall)]
    public static extern uint JsCreateRuntime(uint attributes, IntPtr callback, out IntPtr runtime);
    [DllImport("ChakraCore.dll", CallingConvention = CallingConvention.StdCall)]
    public static extern uint JsCreateContext(IntPtr runtime, out IntPtr context);
    [DllImport("ChakraCore.dll", CallingConvention = CallingConvention.StdCall)]
    public static extern uint JsSetCurrentContext(IntPtr context);
    [DllImport("ChakraCore.dll", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    public static extern uint JsParseScript(string script, UIntPtr cookie, string sourceUrl, out IntPtr result);
    [DllImport("ChakraCore.dll", CallingConvention = CallingConvention.StdCall)]
    public static extern uint JsGetAndClearException(out IntPtr exception);
    [DllImport("ChakraCore.dll", CallingConvention = CallingConvention.StdCall)]
    public static extern uint JsConvertValueToString(IntPtr value, out IntPtr text);
    [DllImport("ChakraCore.dll", CallingConvention = CallingConvention.StdCall)]
    public static extern uint JsStringToPointer(IntPtr value, out IntPtr chars, out UIntPtr length);
    [DllImport("ChakraCore.dll", CallingConvention = CallingConvention.StdCall)]
    public static extern uint JsDisposeRuntime(IntPtr runtime);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr LoadLibrary(string path);
}
'@
if ([ChakraProbe]::LoadLibrary((Resolve-Path $Dll).Path) -eq [IntPtr]::Zero) {
    throw "Unable to load ChakraCore: $([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
}
$runtime = [IntPtr]::Zero
$context = [IntPtr]::Zero
if ([ChakraProbe]::JsCreateRuntime(0, [IntPtr]::Zero, [ref]$runtime) -ne 0) { throw 'JsCreateRuntime failed' }
try {
    if ([ChakraProbe]::JsCreateContext($runtime, [ref]$context) -ne 0) { throw 'JsCreateContext failed' }
    if ([ChakraProbe]::JsSetCurrentContext($context) -ne 0) { throw 'JsSetCurrentContext failed' }

    function Test-Source([string]$label, [string]$source) {
        $result = [IntPtr]::Zero
        $code = [ChakraProbe]::JsParseScript($source, [UIntPtr]::Zero, $label, [ref]$result)
        $message = $null
        if ($code -ne 0) {
            $exception = [IntPtr]::Zero
            if ([ChakraProbe]::JsGetAndClearException([ref]$exception) -eq 0) {
                $value = [IntPtr]::Zero
                $pointer = [IntPtr]::Zero
                $length = [UIntPtr]::Zero
                if ([ChakraProbe]::JsConvertValueToString($exception, [ref]$value) -eq 0 -and
                    [ChakraProbe]::JsStringToPointer($value, [ref]$pointer, [ref]$length) -eq 0) {
                    $message = [Runtime.InteropServices.Marshal]::PtrToStringUni($pointer, [int]$length.ToUInt64())
                }
            }
        }
        return [ordered]@{ source = $label; parseSucceeded = ($code -eq 0)
                           errorCode = ('0x{0:X8}' -f $code); error = $message }
    }

    $baseline = Test-Source 'baseline' 'var value = 1 + 2;'
    if (!$baseline.parseSucceeded) { throw 'ChakraCore baseline failed' }
    $assets = @(Get-Content (Join-Path $AssetsDirectory 'manifest.json') -Raw | ConvertFrom-Json)
    if (!$assets.Count) { throw 'No startup scripts were captured' }
    $samples = foreach ($asset in $assets) {
        $file = Join-Path $AssetsDirectory $asset.file
        if ((Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne $asset.sha256) {
            throw "Hash mismatch for $($asset.file)"
        }
        $result = Test-Source $asset.url ([IO.File]::ReadAllText($file))
        $result['sha256'] = $asset.sha256
        $result
    }
    [ordered]@{
        engine = 'ChakraCore 1.3.0 x64 (October 2016)'
        scope = 'Classic JavaScript parser only; not EdgeHTML or Windows Mobile'
        baseline = $baseline
        samples = @($samples)
    } | ConvertTo-Json -Depth 8 | Set-Content -Encoding UTF8 $Output
    Get-Content $Output
} finally {
    [void][ChakraProbe]::JsSetCurrentContext([IntPtr]::Zero)
    [void][ChakraProbe]::JsDisposeRuntime($runtime)
}
