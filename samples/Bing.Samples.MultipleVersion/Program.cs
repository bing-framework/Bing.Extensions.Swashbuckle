using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Bing.Samples.MultipleVersion
{
    /// <summary>示例应用入口</summary>
    public class Program
    {
        /// <summary>启动示例应用</summary>
        /// <param name="args">命令行参数</param>
        public static void Main(string[] args)
        {
            CreateHostBuilder(args).Build().Run();
        }

        /// <summary>配置示例应用宿主</summary>
        /// <param name="args">命令行参数</param>
        /// <returns>使用 Startup 的宿主生成器</returns>
        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                .ConfigureWebHostDefaults(web => web.UseStartup<Startup>());
    }
}
