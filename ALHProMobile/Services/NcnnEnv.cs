using System;
using System.Runtime.InteropServices;

namespace ALHProMobile.Services;

public static class NcnnEnv
{
	[DllImport("libc.so")]
	private static extern int setenv(string name, string value, int overwrite);

	public static void Ensure()
	{
		try
		{
			setenv("KMP_AFFINITY", "disabled", 1);
			setenv("OMP_PROC_BIND", "false", 1);
			Environment.SetEnvironmentVariable("KMP_AFFINITY", "disabled");
			Environment.SetEnvironmentVariable("OMP_PROC_BIND", "false");
		}
		catch
		{
		}
	}
}
