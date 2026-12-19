using System.Text.Json.Serialization;
using Newtonsoft.Json;

namespace Bing.Samples.Api.Models.Requests
{
    /// <summary>
    /// Post Json属性请求
    /// </summary>
    public class PostJsonPropertyRequest
    {
        /// <summary>
        /// 名称
        /// </summary>
        public string Name { get; set; } = null!;

        /// <summary>
        /// 昵称
        /// </summary>
        [JsonProperty("nickname")]
        public string OtherName { get; set; } = null!;

        /// <summary>
        /// Json属性名
        /// </summary>
        [JsonPropertyName("jsonPropertyName")]
        public string SerializeName { get; set; } = null!;

        /// <summary>
        /// 子属性
        /// </summary>
        public PostJsonPropertyChildRequest Child { get; set; } = null!;
    }

    /// <summary>
    /// Post Json子属性请求
    /// </summary>
    public class PostJsonPropertyChildRequest
    {
        /// <summary>
        /// 名称
        /// </summary>
        public string Name { get; set; } = null!;

        /// <summary>
        /// 昵称
        /// </summary>
        [JsonProperty("nickname")]
        public string OtherName { get; set; } = null!;

        /// <summary>
        /// Json属性名
        /// </summary>
        [JsonPropertyName("jsonPropertyName")]
        public string SerializeName { get; set; } = null!;
    }
}
