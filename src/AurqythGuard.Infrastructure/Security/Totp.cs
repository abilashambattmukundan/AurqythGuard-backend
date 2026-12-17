using System.Security.Cryptography;
using System.Text;

namespace AurqythGuard.Infrastructure.Security;

public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    public static string CreateSecret(int bytes = 20)
    {
        var raw=RandomNumberGenerator.GetBytes(bytes);
        return Base32Encode(raw);
    }
    public static bool Verify(string secret,string? code,DateTimeOffset now,int window=1)
    {
        if(string.IsNullOrWhiteSpace(code)||code.Length!=6||!code.All(char.IsDigit))return false;
        byte[] key;
        try{key=Base32Decode(secret);}catch(FormatException){return false;}
        var counter=now.ToUnixTimeSeconds()/30;
        for(var offset=-window;offset<=window;offset++)
        {
            var message=BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(counter+offset));
            var hash=HMACSHA1.HashData(key,message);
            var index=hash[^1]&0x0f;
            var binary=((hash[index]&0x7f)<<24)|(hash[index+1]<<16)|(hash[index+2]<<8)|hash[index+3];
            var expected=(binary%1_000_000).ToString("D6",System.Globalization.CultureInfo.InvariantCulture);
            if(CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected),Encoding.ASCII.GetBytes(code)))return true;
        }
        return false;
    }
    public static string Base32Encode(byte[] data)
    {
        var output=new StringBuilder();var buffer=0;var bits=0;
        foreach(var value in data){buffer=(buffer<<8)|value;bits+=8;while(bits>=5){output.Append(Alphabet[(buffer>>(bits-5))&31]);bits-=5;}}
        if(bits>0)output.Append(Alphabet[(buffer<<(5-bits))&31]);
        return output.ToString();
    }
    private static byte[] Base32Decode(string value)
    {
        var clean=value.TrimEnd('=').ToUpperInvariant();var output=new List<byte>();var buffer=0;var bits=0;
        foreach(var ch in clean){var index=Alphabet.IndexOf(ch);if(index<0)throw new FormatException();buffer=(buffer<<5)|index;bits+=5;if(bits>=8){output.Add((byte)(buffer>>(bits-8)));bits-=8;}}
        return output.ToArray();
    }
}
