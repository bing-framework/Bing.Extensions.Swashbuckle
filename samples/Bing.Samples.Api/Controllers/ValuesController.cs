using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;

namespace Bing.Samples.Api.Controllers
{
    /// <summary>
    /// 值
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    public class ValuesController : ControllerBase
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
        public void Delete(int id)
        {
        }

        /// <summary>回显示例名称</summary>
        /// <param name="id">示例编号</param>
        /// <param name="name">路由中的名称</param>
        /// <param name="value">查询参数</param>
        /// <returns>路由中的名称</returns>
        [HttpGet("{id}/{name}/demo")]
        public string GetName(string id, string name, [FromQuery] SampleNameValue value)
        {
            return name;
        }
    }
}
