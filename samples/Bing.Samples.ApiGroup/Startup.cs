using System;
using Bing.Samples.Common;
using Bing.Swashbuckle;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Serialization;

namespace Bing.Samples.ApiGroup
{
    /// <summary>
    /// 启动配置
    /// </summary>
    public class Startup
    {
        /// <summary>
        /// 初始化一个<see cref="Startup"/>类型的实例
        /// </summary>
        /// <param name="configuration">配置</param>
        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
        }

        /// <summary>
        /// 配置
        /// </summary>
        public IConfiguration Configuration { get; }

        /// <summary>
        /// 配置服务
        /// </summary>
        /// <param name="services">服务集合</param>
        public void ConfigureServices(IServiceCollection services)
        {
            // 配置跨域
            services.AddCors();
            #region Swagger相关操作

            services.AddSwaggerEx(o =>
            {
                StartupConfig.ConfigureServicesByApiGroup(o);
                o.EnableCached = true;
                // 公共配置先读取 XML，再用显式注解覆盖同名字段。
                o.AddSwaggerGenAction += swagger =>
                {
                    swagger.EnableAnnotations();
                    swagger.UseOneOfForPolymorphism();
                    swagger.UseAllOfForInheritance();
                    swagger.SelectSubTypesUsing(type => type == typeof(Notice)
                        ? new[] { typeof(EmailNotice), typeof(SmsNotice) } : Type.EmptyTypes);
                    swagger.SelectDiscriminatorNameUsing(type => type == typeof(Notice) ? nameof(Notice.Kind) : null);
                    swagger.SelectDiscriminatorValueUsing(type => type == typeof(EmailNotice) ? "email"
                        : type == typeof(SmsNotice) ? "sms" : null);
                    swagger.SchemaFilter<NoticeSchemaFilter>();
                };
            });

            // 启用 JSON.NET
            services.AddSwaggerGenNewtonsoftSupport();

            #endregion

            services
                .AddControllers()
                .AddNewtonsoftJson(o => { o.SerializerSettings.ContractResolver = new DefaultContractResolver(); })
                .AddControllersAsServices();
            
        }

        /// <summary>
        /// 配置请求管道
        /// </summary>
        public void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            if (env.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }
            app.UseRouting();
            app.UseCors(builder =>
            {
                builder
                    .AllowAnyOrigin()
                    .AllowAnyHeader()
                    .AllowAnyMethod();
            });
            #region Swagger相关操作

            app.UseSwaggerEx(o =>
            {
                StartupConfig.ConfigureByApiGroup(o);
            });

            #endregion

            app.UseEndpoints(routes =>
            {
                routes.MapControllerRoute("areaRoute", "{area:exists}/{controller}/{action=Index}/{id?}");
                routes.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
            });
        }

    }
}
