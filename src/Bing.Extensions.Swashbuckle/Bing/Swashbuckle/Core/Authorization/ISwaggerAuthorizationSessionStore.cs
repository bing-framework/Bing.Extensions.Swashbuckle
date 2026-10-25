using Microsoft.AspNetCore.Authentication.Cookies;

namespace Bing.Swashbuckle.Core.Authorization;

/// <summary>文档专用票据存储。替换为共享实现时还须共享 Data Protection 密钥。</summary>
public interface ISwaggerAuthorizationSessionStore : ITicketStore { }
