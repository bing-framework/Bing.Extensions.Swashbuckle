using System.Collections.Generic;
using Bing.Samples.Common;
using Bing.Swashbuckle.Attributes;
using Microsoft.AspNetCore.Mvc;

namespace Bing.Samples.ApiGroup.Controllers
{
    /// <summary>
    /// 测试 控制器
    /// </summary>
    [ApiController]
    [SwaggerApiGroup(ApiGroupSample.Test)]
    [Route("api/[controller]")]
    public class TestController : Controller
    {
        /// <summary>
        /// 获取列表
        /// </summary>
        [HttpGet(Name = "ListTests")]
        public ActionResult<IEnumerable<string>> Get()
        {
            return new string[] { "value1", "value2" };
        }

        /// <summary>
        /// 获取详情
        /// </summary>
        /// <param name="id">标识</param>
        [HttpGet("{id}", Name = "GetTest")]
        public ActionResult<string> Get(int id)
        {
            return "value";
        }

        /// <summary>
        /// 新增
        /// </summary>
        /// <param name="value">值</param>
        [HttpPost(Name = "CreateTest")]
        public void Post([FromBody] string value)
        {
        }

        /// <summary>
        /// 修改
        /// </summary>
        /// <param name="id">标识</param>
        /// <param name="value">值</param>
        [HttpPut("{id}", Name = "UpdateTest")]
        public void Put(int id, [FromBody] string value)
        {
        }

        /// <summary>
        /// 删除
        /// </summary>
        /// <param name="id">标识</param>
        [HttpDelete("{id}", Name = "DeleteTest")]
        public void Delete(int id)
        {
        }
    }
}
