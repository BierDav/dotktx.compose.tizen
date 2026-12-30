## Assemblies checked against .NET 8 reference assemblies

| Assembly | type refs | member refs | unresolved on net8 |
|---|---:|---:|---:|
| DotKt.Stdlib.dll | 133 | 3198 | 5 |
| DotKtX.AndroidX.Annotation.dll | 22 | 14 | 0 |
| DotKtX.AndroidX.Collection.dll | 157 | 1688 | 1 |
| DotKtX.AndroidX.Compose.Runtime.Annotation.dll | 19 | 12 | 0 |
| DotKtX.AndroidX.Compose.Runtime.dll | 351 | 3754 | 1 |
| DotKtX.AtomicFU.dll | 59 | 132 | 0 |
| DotKtX.Coroutines.dll | 218 | 5536 | 1 |
| HelloKotlin.dll | 85 | 129 | 0 |

Framework references lowered to .NET 8: 29 (System.Collections 10.0.0.0, System.Collections.Concurrent 10.0.0.0, System.Console 10.0.0.0, System.Linq 10.0.0.0, System.Runtime 10.0.0.0, System.Runtime.InteropServices 10.0.0.0, System.Security.Cryptography 10.0.0.0, System.Text.Encoding.Extensions 10.0.0.0, System.Text.RegularExpressions 10.0.0.0, System.Threading 10.0.0.0, System.Threading.Thread 10.0.0.0, System.Threading.ThreadPool 10.0.0.0)

UnsafeAccessor methods rewritten to IL bodies: 444, skipped: 0

- DotKt.Stdlib.dll: DurationKt.dotkt$unsafe$16$get_allowSign -> get_allowSign
- DotKt.Stdlib.dll: DurationKt.dotkt$unsafe$17$get_overflowThreshold -> get_overflowThreshold
- DotKt.Stdlib.dll: DurationKt.dotkt$unsafe$18$get_lastDigitMax -> get_lastDigitMax
- DotKt.Stdlib.dll: DurationKt.dotkt$unsafe$19$get_overflowLimit -> get_overflowLimit
- DotKt.Stdlib.dll: ReflectedTypeRuntimeKt.dotkt$unsafe$44$_classifierName_k__BackingField -> <classifierName>k__BackingField
- DotKt.Stdlib.dll: ReflectedTypeRuntimeKt.dotkt$unsafe$45$_classifier_k__BackingField -> <classifier>k__BackingField
- DotKt.Stdlib.dll: ReflectedTypeRuntimeKt.dotkt$unsafe$46$_arguments_k__BackingField -> <arguments>k__BackingField
- DotKt.Stdlib.dll: UuidKt.dotkt$unsafe$57$HEX_DIGITS_TO_LONG_DECIMAL -> HEX_DIGITS_TO_LONG_DECIMAL
- DotKt.Stdlib.dll: ArrayDeque`2.dotkt$unsafe$1$get_emptyElementData -> get_emptyElementData
- DotKt.Stdlib.dll: Base64.dotkt$unsafe$2$base64UrlEncodeMap -> base64UrlEncodeMap
- DotKt.Stdlib.dll: Base64.dotkt$unsafe$3$base64EncodeMap -> base64EncodeMap
- DotKt.Stdlib.dll: Base64.dotkt$unsafe$4$base64UrlDecodeMap -> base64UrlDecodeMap
- DotKt.Stdlib.dll: Base64.dotkt$unsafe$5$base64DecodeMap -> base64DecodeMap
- DotKt.Stdlib.dll: ClrAuthoredRawCollection.dotkt$unsafe$6$checkedMapCopyArray -> checkedMapCopyArray
- DotKt.Stdlib.dll: ClrSubList`2.dotkt$unsafe$7$clrCheckSubListBounds -> clrCheckSubListBounds
- DotKt.Stdlib.dll: ClrProjectedListView`2.dotkt$unsafe$8$clrCheckSubListBounds -> clrCheckSubListBounds
- DotKt.Stdlib.dll: ClrProjectedMutableSubList`3.dotkt$unsafe$9$clrCheckSubListBounds -> clrCheckSubListBounds
- DotKt.Stdlib.dll: ClrMutableSubList`2.dotkt$unsafe$10$clrCheckSubListBounds -> clrCheckSubListBounds
- DotKt.Stdlib.dll: ClrReadOnlyMapValues`2.dotkt$unsafe$11$hasValue -> hasValue
- DotKt.Stdlib.dll: ClrNativeMapAccess.dotkt$unsafe$12$invokeMap -> invokeMap
- DotKt.Stdlib.dll: ClrNativeMapAccess.dotkt$unsafe$13$nativeMapView -> nativeMapView
- DotKt.Stdlib.dll: ClrNativeMapCursor.dotkt$unsafe$14$invokeMap -> invokeMap
- DotKt.Stdlib.dll: DeepRecursiveScopeImpl`3.dotkt$unsafe$15$UNDEFINED_RESULT -> UNDEFINED_RESULT
- DotKt.Stdlib.dll: Duration.dotkt$unsafe$20$durationOf -> durationOf
- DotKt.Stdlib.dll: Duration.dotkt$unsafe$21$durationOfNanosNormalized -> durationOfNanosNormalized
- DotKt.Stdlib.dll: Duration.dotkt$unsafe$22$addMillisWithoutOverflow -> addMillisWithoutOverflow
- DotKt.Stdlib.dll: Duration.dotkt$unsafe$23$isInfiniteMillis -> isInfiniteMillis
- DotKt.Stdlib.dll: Duration.dotkt$unsafe$24$durationOfMillis -> durationOfMillis
- DotKt.Stdlib.dll: Duration.dotkt$unsafe$25$durationOfMillisNormalized -> durationOfMillisNormalized
- DotKt.Stdlib.dll: Duration.dotkt$unsafe$26$nanosToMillis -> nanosToMillis
- DotKt.Stdlib.dll: Duration.dotkt$unsafe$27$millisToNanos -> millisToNanos
- DotKt.Stdlib.dll: Duration.dotkt$unsafe$28$durationOfNanos -> durationOfNanos
- DotKt.Stdlib.dll: $Companion.dotkt$unsafe$31$isFiniteMillis -> isFiniteMillis
- DotKt.Stdlib.dll: $Companion.dotkt$unsafe$32$isInfiniteMillis -> isInfiniteMillis
- DotKt.Stdlib.dll: $Companion.dotkt$unsafe$33$parseDuration -> parseDuration
- DotKt.Stdlib.dll: $Companion.dotkt$unsafe$34$durationOfMillis -> durationOfMillis
- DotKt.Stdlib.dll: LongParser.dotkt$unsafe$29$multiplyBy10 -> multiplyBy10
- DotKt.Stdlib.dll: FractionalParser.dotkt$unsafe$30$multiplyBy10 -> multiplyBy10
- DotKt.Stdlib.dll: HashMap`5.dotkt$unsafe$35$clrMapString -> clrMapString
- DotKt.Stdlib.dll: HashMap`5.dotkt$unsafe$36$checkMapLoadFactor -> checkMapLoadFactor

## Unresolved references

| Assembly | Kind | Reference | Scope |
|---|---|---|---|
| DotKt.Stdlib.dll | method | `System.Array System.Array::CreateInstanceFromArrayType(System.Type,System.Int32)` | System.Runtime |
| DotKt.Stdlib.dll | method | `System.Boolean System.Delegate::get_HasSingleTarget()` | System.Runtime |
| DotKt.Stdlib.dll | type | `System.Collections.Generic.OrderedDictionary`2` | System.Collections |
| DotKt.Stdlib.dll | method | `System.Void System.Collections.Generic.OrderedDictionary`2<!!0,!!1>::.ctor(System.Int32,System.Collections.Generic.IEqualityComparer`1<!0>)` | System.Collections |
| DotKt.Stdlib.dll | method | `System.Void System.Collections.Generic.OrderedDictionary`2<!!0,!!1>::Add(!0,!1)` | System.Collections |
| DotKtX.AndroidX.Collection.dll | type | `System.Collections.Generic.OrderedDictionary`2` | System.Collections |
| DotKtX.AndroidX.Compose.Runtime.dll | type | `System.Collections.Generic.OrderedDictionary`2` | System.Collections |
| DotKtX.Coroutines.dll | type | `System.Collections.Generic.OrderedDictionary`2` | System.Collections |
