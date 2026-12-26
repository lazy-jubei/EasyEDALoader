using System;
using Newtonsoft.Json;

namespace EasyEDA_Loader
{
    // CircuitMaker ships Newtonsoft.Json 9, which does not have the generic JsonConverter<T> of version 11 and later.
    public abstract class JsonConverter<T> : JsonConverter
    {
        public sealed override bool CanConvert(Type objectType) => typeof(T).IsAssignableFrom(objectType);

        public sealed override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) =>
            WriteJson(writer, (T)value, serializer);

        public sealed override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            bool has = existingValue is T;
            return ReadJson(reader, objectType, has ? (T)existingValue : default(T), has, serializer);
        }

        public abstract void WriteJson(JsonWriter writer, T value, JsonSerializer serializer);

        public abstract T ReadJson(JsonReader reader, Type objectType, T existingValue, bool hasExistingValue, JsonSerializer serializer);
    }
}
