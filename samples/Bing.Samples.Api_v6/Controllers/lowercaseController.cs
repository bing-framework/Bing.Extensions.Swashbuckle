using System.Collections.Generic;
using Bing.Samples.Api.Models;
using Bing.Swashbuckle.Attributes;
using Microsoft.AspNetCore.Mvc;

namespace Bing.Samples.Api.Controllers
{
    /// <summary>
    /// 小写控制器
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [SwaggerApiGroup(GroupSample.Demo)]
    [SwaggerApiGroup(GroupSample.Test)]
    // ReSharper disable once InconsistentNaming
    public class lowercaseController : ControllerBase
    {
        /// <summary>获取示例值列表</summary>
        /// <returns>示例字符串集合</returns>
        [HttpGet]
        public ActionResult<IEnumerable<string>> Get()
        {
            return new string[] { "value1", "value2" };
        }

        /// <summary>按编号获取示例值</summary>
        /// <param name="id">示例编号</param>
        /// <returns>示例字符串</returns>
        [HttpGet("{id}")]
        public ActionResult<string> Get(int id)
        {
            return "value";
        }

        /// <summary>演示提交示例值</summary>
        /// <param name="value">提交的字符串</param>
        [HttpPost]
        public void Post([FromBody] string value)
        {
        }

        /// <summary>演示更新示例值</summary>
        /// <param name="id">示例编号</param>
        /// <param name="value">更新后的字符串</param>
        [HttpPut("{id}")]
        public void Put(int id, [FromBody] string value)
        {
        }

        /// <summary>演示删除示例值</summary>
        /// <param name="id">示例编号</param>
        [HttpDelete("{id}")]
        [SwaggerApiGroup(GroupSample.Login)]
        public void Delete(int id)
        {
        }
    }
}
